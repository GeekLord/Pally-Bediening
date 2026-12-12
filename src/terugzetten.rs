//! Copy a file back across drives without overwriting an existing destination.
//! On failure the source is retained; the destination may contain a partial
//! copy and must be inspected before retrying.
use std::fs::{File, FileTimes, OpenOptions};
use std::io;
use std::path::Path;

#[cfg(windows)]
fn open_bron(bron: &Path) -> io::Result<File> {
    use std::os::windows::fs::OpenOptionsExt;
    // DELETE access allows deletion by handle after copying. Deny sharing for
    // writes and deletion so another process cannot replace or edit the file.
    const GENERIC_READ: u32 = 0x8000_0000;
    const DELETE: u32 = 0x0001_0000;
    const FILE_SHARE_READ: u32 = 1;
    const OPEN_REPARSE_POINT: u32 = 0x0020_0000;
    OpenOptions::new().read(true).access_mode(GENERIC_READ | DELETE).share_mode(FILE_SHARE_READ).custom_flags(OPEN_REPARSE_POINT).open(bron)
}

#[cfg(not(windows))]
fn open_bron(bron: &Path) -> io::Result<File> { File::open(bron) }

#[cfg(windows)]
fn mag_kopieren(meta: &std::fs::Metadata) -> bool {
    use std::os::windows::fs::MetadataExt;
    meta.is_file() && meta.file_attributes() & 0x400 == 0
}

#[cfg(not(windows))]
fn mag_kopieren(meta: &std::fs::Metadata) -> bool { meta.is_file() && !meta.file_type().is_symlink() }

#[cfg(windows)]
fn verwijder_bron(input: &File, _: &Path) -> io::Result<()> {
    use std::os::windows::io::AsRawHandle;
    #[link(name = "kernel32")]
    extern "system" {
        fn SetFileInformationByHandle(handle: *mut std::ffi::c_void, class: i32, info: *const std::ffi::c_void, size: u32) -> i32;
    }
    // FILE_DISPOSITION_INFO has one BOOLEAN; the open handle identifies the
    // exact file and the OS removes it on close (no path replacement race).
    let delete_file: u8 = 1;
    let ok = unsafe { SetFileInformationByHandle(input.as_raw_handle(), 4, &delete_file as *const u8 as *const _, 1) };
    if ok == 0 { Err(io::Error::last_os_error()) } else { Ok(()) }
}

#[cfg(not(windows))]
fn verwijder_bron(_: &File, bron: &Path) -> io::Result<()> { std::fs::remove_file(bron) }

pub fn bestand(bron: &Path, doel: &Path) -> Result<(), String> {
    let meta = std::fs::symlink_metadata(bron).map_err(|e| e.to_string())?;
    if !meta.is_file() || meta.file_type().is_symlink() {
        return Err("Moving a folder or link back across drives is not supported. The source was left in place.".into());
    }
    let mut input = open_bron(bron).map_err(|e| e.to_string())?;
    let origineel = input.metadata().map_err(|e| e.to_string())?;
    if !mag_kopieren(&origineel) {
        return Err("Moving a folder or link back across drives is not supported. The source was left in place.".into());
    }
    let gewijzigd = origineel.modified().map_err(|e| e.to_string())?;
    let mut opties = OpenOptions::new();
    opties.write(true).create_new(true);
    #[cfg(windows)]
    {
        use std::os::windows::fs::OpenOptionsExt;
        opties.share_mode(0); // Keep the destination stable until the source is removed.
    }
    let mut output = opties.open(doel).map_err(|e| format!("Could not create {}: {}", doel.display(), e))?;
    let kopie = (|| -> io::Result<()> {
        let n = io::copy(&mut input, &mut output)?;
        let na = input.metadata()?;
        if n != origineel.len() || na.len() != origineel.len() || na.modified()? != gewijzigd {
            return Err(io::Error::new(io::ErrorKind::Other, "The source changed while it was being copied"));
        }
        output.set_permissions(origineel.permissions())?;
        output.set_times(FileTimes::new().set_modified(gewijzigd))?;
        output.sync_all()
    })();
    if let Err(e) = kopie {
        return Err(format!("Could not copy back: {}. The source remains at {}; a partial copy may exist at {}. Check it before retrying.", e, bron.display(), doel.display()));
    }
    verwijder_bron(&input, bron).map_err(|e| format!("The copy was made at {}, but the source at {} could not be removed: {}. Both remain; check them before retrying.", doel.display(), bron.display(), e))?;
    drop(input);
    drop(output);
    Ok(())
}

#[cfg(test)]
mod proef {
    use super::*;
    use std::path::PathBuf;
    use std::sync::atomic::{AtomicUsize, Ordering};
    static N: AtomicUsize = AtomicUsize::new(0);
    struct Temp(PathBuf);
    impl Temp {
        fn nieuw() -> Self {
            let p = std::env::temp_dir().join(format!("pally-terug-{}-{}", std::process::id(), N.fetch_add(1, Ordering::Relaxed)));
            std::fs::create_dir(&p).unwrap();
            Self(p)
        }
    }
    impl Drop for Temp { fn drop(&mut self) { let _ = std::fs::remove_dir_all(&self.0); } }

    #[test]
    fn bestand_terugzetten_verwijdert_bron_pas_na_kopie() {
        let tmp = Temp::nieuw();
        let bron = tmp.0.join("nieuw");
        let doel = tmp.0.join("oud");
        std::fs::write(&bron, b"saved").unwrap();
        let tijd = std::fs::metadata(&bron).unwrap().modified().unwrap();
        bestand(&bron, &doel).unwrap();
        assert!(!bron.exists());
        assert_eq!(std::fs::read(&doel).unwrap(), b"saved");
        assert_eq!(std::fs::metadata(doel).unwrap().modified().unwrap(), tijd);
    }

    #[test]
    fn bestaand_doel_blijft_ongewijzigd_en_bron_blijft_bestaan() {
        let tmp = Temp::nieuw();
        let bron = tmp.0.join("nieuw");
        let doel = tmp.0.join("oud");
        std::fs::write(&bron, b"source").unwrap();
        std::fs::write(&doel, b"important").unwrap();
        assert!(bestand(&bron, &doel).is_err());
        assert_eq!(std::fs::read(bron).unwrap(), b"source");
        assert_eq!(std::fs::read(doel).unwrap(), b"important");
    }

    #[cfg(target_os = "linux")]
    #[test]
    fn herstel_over_verschillende_bestandssystemen_indien_beschikbaar() {
        use std::os::unix::fs::MetadataExt;
        let tmp = Temp::nieuw();
        let andere = Path::new("/dev/shm");
        let (Ok(a), Ok(b)) = (std::fs::metadata(&tmp.0), std::fs::metadata(andere)) else { return };
        if a.dev() == b.dev() { return; }
        let doel = andere.join(format!("pally-test-{}-{}", std::process::id(), N.fetch_add(1, Ordering::Relaxed)));
        let bron = tmp.0.join("nieuw");
        std::fs::write(&bron, b"cross-device").unwrap();
        let resultaat = bestand(&bron, &doel);
        if resultaat.is_ok() {
            assert_eq!(std::fs::read(&doel).unwrap(), b"cross-device");
            assert!(!bron.exists());
        }
        let _ = std::fs::remove_file(&doel);
        resultaat.unwrap();
    }

    #[cfg(windows)]
    #[test]
    fn vergrendelde_bron_blijft_ongemoeid() {
        use std::os::windows::fs::OpenOptionsExt;
        let tmp = Temp::nieuw();
        let bron = tmp.0.join("nieuw");
        let doel = tmp.0.join("oud");
        std::fs::write(&bron, b"important").unwrap();
        let slot = OpenOptions::new().write(true).share_mode(0).open(&bron).unwrap();
        assert!(bestand(&bron, &doel).is_err());
        assert!(!doel.exists());
        drop(slot);
        assert_eq!(std::fs::read(&bron).unwrap(), b"important");
    }

    #[test]
    fn mappen_worden_niet_tussen_schijven_verplaatst() {
        let tmp = Temp::nieuw();
        let bron = tmp.0.join("map");
        let doel = tmp.0.join("oud");
        std::fs::create_dir(&bron).unwrap();
        assert!(bestand(&bron, &doel).is_err());
        assert!(bron.is_dir());
        assert!(!doel.exists());
    }
}
