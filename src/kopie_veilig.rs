//! Safety checks for recursive folder copies. All checks run before creating
//! the destination; links encountered while copying are rejected as well.

use std::path::{Path, PathBuf};

/// Resolve the existing ancestor before adding missing path components, so a
/// junction/symlink to the source cannot hide a recursive destination.
fn absoluut_met_ontbrekend(p: &Path) -> std::io::Result<PathBuf> {
    let mut voorouder = p;
    let mut ontbrekend = Vec::new();
    loop {
        match std::fs::symlink_metadata(voorouder) {
            Ok(_) => break,
            Err(e) if e.kind() == std::io::ErrorKind::NotFound => {
                let naam = voorouder.file_name().ok_or_else(|| std::io::Error::new(std::io::ErrorKind::InvalidInput, "Cannot resolve destination path"))?;
                ontbrekend.push(naam.to_os_string());
                voorouder = voorouder.parent().ok_or_else(|| std::io::Error::new(std::io::ErrorKind::InvalidInput, "Cannot resolve destination path"))?;
            }
            Err(e) => return Err(e),
        }
    }
    let mut absoluut = std::fs::canonicalize(voorouder)?;
    for naam in ontbrekend.into_iter().rev() {
        absoluut.push(naam);
    }
    Ok(absoluut)
}

#[cfg(windows)]
fn binnen(of_gelijk: &Path, map: &Path) -> bool {
    // Windows paths are usually case-insensitive. Compare components, not
    // string prefixes (C:\\folder2 is not inside C:\\folder).
    let doel: Vec<_> = of_gelijk.components().collect();
    let bron: Vec<_> = map.components().collect();
    doel.len() >= bron.len() && bron.iter().zip(doel.iter()).all(|(a, b)| {
        a.as_os_str().to_string_lossy().to_lowercase() == b.as_os_str().to_string_lossy().to_lowercase()
    })
}

#[cfg(not(windows))]
fn binnen(of_gelijk: &Path, map: &Path) -> bool {
    of_gelijk.starts_with(map)
}

pub fn controleer_doel(bron: &Path, doel: &Path) -> Result<(), String> {
    let bron = std::fs::canonicalize(bron).map_err(|e| format!("Cannot resolve the source folder: {e}"))?;
    let doel = absoluut_met_ontbrekend(doel).map_err(|e| format!("Cannot resolve the destination: {e}"))?;
    if binnen(&doel, &bron) {
        return Err("A folder cannot be copied or moved into itself. Choose a different destination.".into());
    }
    Ok(())
}

fn is_link(m: &std::fs::Metadata) -> bool {
    if m.file_type().is_symlink() {
        return true;
    }
    #[cfg(windows)]
    {
        use std::os::windows::fs::MetadataExt;
        // Do not traverse junctions or other reparse points.
        if m.file_attributes() & 0x400 != 0 {
            return true;
        }
    }
    false
}

const MAX_DIEPTE: usize = 128;

/// Scan before making the destination, and re-check each entry while copying.
pub fn controleer_inhoud(map: &Path) -> std::io::Result<()> {
    let mut te_doen = vec![(map.to_path_buf(), 0)];
    while let Some((map, diepte)) = te_doen.pop() {
        for item in std::fs::read_dir(map)? {
            let item = item?;
            let m = std::fs::symlink_metadata(item.path())?;
            if is_link(&m) {
                return Err(std::io::Error::new(std::io::ErrorKind::InvalidInput, "Folder contains a link or reparse point; it was not copied"));
            }
            if m.is_dir() {
                if diepte >= MAX_DIEPTE {
                    return Err(std::io::Error::new(std::io::ErrorKind::InvalidInput, "Folder nesting is too deep; it was not copied"));
                }
                te_doen.push((item.path(), diepte + 1));
            }
        }
    }
    Ok(())
}

pub fn kopieer_map(bron: &Path, doel: &Path) -> std::io::Result<()> {
    fn kopieer(bron: &Path, doel: &Path, diepte: usize) -> std::io::Result<()> {
        std::fs::create_dir(doel)?;
        for item in std::fs::read_dir(bron)? {
            let item = item?;
            let m = std::fs::symlink_metadata(item.path())?;
            if is_link(&m) {
                return Err(std::io::Error::new(std::io::ErrorKind::InvalidInput, "Folder contains a link or reparse point; copying stopped"));
            }
            let naar = doel.join(item.file_name());
            if m.is_dir() {
                if diepte >= MAX_DIEPTE {
                    return Err(std::io::Error::new(std::io::ErrorKind::InvalidInput, "Folder nesting is too deep; copying stopped"));
                }
                kopieer(&item.path(), &naar, diepte + 1)?;
            } else {
                std::fs::copy(item.path(), naar)?;
            }
        }
        Ok(())
    }
    kopieer(bron, doel, 0)
}

#[cfg(test)]
mod proef {
    use super::*;
    use std::sync::atomic::{AtomicUsize, Ordering};
    static VOLGNUMMER: AtomicUsize = AtomicUsize::new(0);

    struct Temp(PathBuf);
    impl Temp {
        fn nieuw() -> Self {
            let p = std::env::temp_dir().join(format!("pally-copy-{}-{}", std::process::id(), VOLGNUMMER.fetch_add(1, Ordering::Relaxed)));
            std::fs::create_dir(&p).unwrap();
            Self(p)
        }
    }
    impl Drop for Temp {
        fn drop(&mut self) { let _ = std::fs::remove_dir_all(&self.0); }
    }

    #[test]
    fn zelf_en_nakomelingen_weigeren_zonder_mappen_te_maken() {
        let tmp = Temp::nieuw();
        let src = tmp.0.join("bron");
        std::fs::create_dir(&src).unwrap();
        for doel in [src.clone(), src.join("kind"), src.join("ontbreekt").join("dieper")] {
            assert!(controleer_doel(&src, &doel).is_err(), "{}", doel.display());
        }
        assert!(!src.join("kind").exists());
        assert!(!src.join("ontbreekt").exists());
        assert!(controleer_doel(&src.join("."), &src.join("kind")).is_err());
    }

    #[test]
    fn geldige_buurmap_kopieert_ook_bij_vergelijkbare_naam() {
        let tmp = Temp::nieuw();
        let src = tmp.0.join("bron");
        let dst = tmp.0.join("bron2");
        std::fs::create_dir(&src).unwrap();
        std::fs::write(src.join("a.txt"), b"test").unwrap();
        controleer_doel(&src, &dst).unwrap();
        controleer_inhoud(&src).unwrap();
        kopieer_map(&src, &dst).unwrap();
        assert_eq!(std::fs::read(dst.join("a.txt")).unwrap(), b"test");
    }

    #[cfg(windows)]
    #[test]
    fn windows_vergelijking_is_niet_hoofdlettergevoelig() {
        assert!(binnen(Path::new(r"C:\Test\Folder\Child"), Path::new(r"c:\test\folder")));
        assert!(!binnen(Path::new(r"C:\Test\Folder2"), Path::new(r"C:\Test\Folder")));
    }

    #[cfg(unix)]
    #[test]
    fn te_diep_niet_kopieren() {
        let tmp = Temp::nieuw();
        let src = tmp.0.join("bron");
        std::fs::create_dir(&src).unwrap();
        let mut p = src.clone();
        for _ in 0..=MAX_DIEPTE {
            p.push("a");
            std::fs::create_dir(&p).unwrap();
        }
        assert!(controleer_inhoud(&src).is_err());
        assert!(!tmp.0.join("kopie").exists());
    }

    #[cfg(unix)]
    #[test]
    fn symbolische_verwijzingen_worden_niet_gevolgd() {
        use std::os::unix::fs::symlink;
        let tmp = Temp::nieuw();
        let src = tmp.0.join("bron");
        std::fs::create_dir(&src).unwrap();
        symlink(&src, tmp.0.join("alias")).unwrap();
        assert!(controleer_doel(&src, &tmp.0.join("alias").join("kind")).is_err());
        symlink(&tmp.0, src.join("lus")).unwrap();
        assert!(controleer_inhoud(&src).is_err());
        assert!(!src.join("kind").exists());
    }
}
