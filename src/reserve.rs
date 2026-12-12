//! Bounded, uniquely named undo backups. A failed backup must prevent overwrite.
use std::fs::{File, OpenOptions};
use std::io::{self, Read, Seek};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};

pub const GRENS: u64 = 100 * 1024 * 1024;
static VOLGNUMMER: AtomicU64 = AtomicU64::new(0);

#[derive(Debug)]
pub enum ReserveFout {
    TeGroot,
    GeenBestand,
    Io(io::Error),
}

impl From<io::Error> for ReserveFout {
    fn from(e: io::Error) -> Self { Self::Io(e) }
}

/// A backup is registered before overwrite. Use exclusive names so two
/// writes in the same millisecond or a leftover file cannot overwrite it.
pub fn maak(input: &mut File, map: &Path) -> Result<PathBuf, ReserveFout> {
    input.rewind()?;
    let m = input.metadata()?;
    if !m.is_file() { return Err(ReserveFout::GeenBestand); }
    if m.len() > GRENS { return Err(ReserveFout::TeGroot); }
    let gewijzigd = m.modified()?;
    std::fs::create_dir_all(map)?;
    let (pad, mut output) = loop {
        let n = VOLGNUMMER.fetch_add(1, Ordering::Relaxed);
        let pad = map.join(format!("reserve-{}-{n}", std::process::id()));
        match OpenOptions::new().write(true).create_new(true).open(&pad) {
            Ok(f) => break (pad, f),
            Err(e) if e.kind() == io::ErrorKind::AlreadyExists => continue,
            Err(e) => return Err(e.into()),
        }
    };
    let resultaat = (|| -> Result<(), ReserveFout> {
        // The source can grow while it is read; never silently exceed the cap.
        let n = io::copy(&mut (&mut *input).take(GRENS + 1), &mut output)?;
        if n > GRENS {
            return Err(ReserveFout::TeGroot);
        }
        let na = input.metadata()?;
        if n != m.len() || na.len() != m.len() || na.modified()? != gewijzigd {
            return Err(io::Error::new(io::ErrorKind::Other, "The source changed while it was being backed up").into());
        }
        output.sync_all()?;
        output.set_permissions(m.permissions())?;
        Ok(())
    })();
    drop(output);
    if let Err(e) = resultaat {
        let _ = std::fs::remove_file(&pad);
        return Err(e);
    }
    Ok(pad)
}

#[cfg(test)]
mod proef {
    use super::*;
    use std::sync::atomic::{AtomicUsize, Ordering};
    static TELLER: AtomicUsize = AtomicUsize::new(0);
    struct Temp(PathBuf);
    impl Temp {
        fn nieuw() -> Self {
            let p = std::env::temp_dir().join(format!("pally-reserve-{}-{}", std::process::id(), TELLER.fetch_add(1, Ordering::Relaxed)));
            std::fs::create_dir(&p).unwrap();
            Self(p)
        }
    }
    impl Drop for Temp { fn drop(&mut self) { let _ = std::fs::remove_dir_all(&self.0); } }

    #[test]
    fn aparte_kopieen_en_ongewijzigde_bron() {
        let tmp = Temp::nieuw();
        let bron = tmp.0.join("brief.txt");
        let map = tmp.0.join("reserve");
        std::fs::write(&bron, b"first").unwrap();
        let a = maak(&mut File::open(&bron).unwrap(), &map).unwrap();
        std::fs::write(&bron, b"second").unwrap();
        let b = maak(&mut File::open(&bron).unwrap(), &map).unwrap();
        assert_ne!(a, b);
        assert_eq!(std::fs::read(a).unwrap(), b"first");
        assert_eq!(std::fs::read(b).unwrap(), b"second");
        assert_eq!(std::fs::read(bron).unwrap(), b"second");
    }

    #[test]
    fn bestand_boven_limiet_wordt_niet_gekopieerd() {
        let tmp = Temp::nieuw();
        let bron = tmp.0.join("groot");
        let f = File::create(&bron).unwrap();
        f.set_len(GRENS + 1).unwrap();
        assert!(matches!(maak(&mut File::open(&bron).unwrap(), &tmp.0.join("reserve")), Err(ReserveFout::TeGroot)));
        assert_eq!(std::fs::metadata(bron).unwrap().len(), GRENS + 1);
        assert!(!tmp.0.join("reserve").exists());
    }

    #[test]
    fn opslagfout_en_ontbrekende_bron_worden_gemeld() {
        let tmp = Temp::nieuw();
        let bron = tmp.0.join("brief");
        let map = tmp.0.join("geen-map");
        std::fs::write(&bron, b"untouched").unwrap();
        std::fs::write(&map, b"not a directory").unwrap();
        assert!(matches!(maak(&mut File::open(&bron).unwrap(), &map), Err(ReserveFout::Io(_))));
        assert!(File::open(tmp.0.join("ontbreekt")).is_err());
        assert_eq!(std::fs::read(bron).unwrap(), b"untouched");
    }
}
