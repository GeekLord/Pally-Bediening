//! De basis van Pally Bediening.
//! [B01] Taal: Nederlands (eerste taal) en Engels: t("nl", "en").
//! [B02] Mappen: %APPDATA%\Pally Bediening voor instellingen, logboek en de sleutel van Pally.
//! [B03] Instellingen: instellingen.txt, regel voor regel sleutel=waarde, veilig geschreven (.nieuw, .vorige).
//! [B04] Logboek: alles wat Pally op de computer deed (en of jij het goedvond), en de fouten.
//!       Nooit in het logboek: de sleutel van Pally, wachtwoorden of wat er getypt wordt.
//! [B05] Versleutelen met Windows (DPAPI), alleen voor deze gebruiker op deze computer.

use std::collections::BTreeMap;
use std::io::Write;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Mutex;

/// Jaaps versienummer (vier delen). Cargo.toml heeft 0.0.1 (Cargo wil drie delen).
pub const VERSIE: &str = "0.0.0.1";
pub const NAAM: &str = "Pally Bediening";
pub const MAKER_MAIL: &str = "jaap.wortel@gmail.com";

// ---------------------------------------------------------------- [B01] taal

static ENGELS: AtomicBool = AtomicBool::new(false);

pub fn engels() -> bool {
    ENGELS.load(Ordering::Relaxed)
}

/// Een tekst in de gekozen taal.
pub fn t(nl: &str, en: &str) -> String {
    if engels() { en.to_string() } else { nl.to_string() }
}

pub fn taalcode() -> &'static str {
    if engels() { "en" } else { "nl" }
}

/// De taal kiezen: uit de instellingen, uit taal.txt (van het installatieprogramma), of de taal van Windows.
pub fn kies_taal() {
    let mut taal = lees("taal", "");
    let bestand = programmamap().join("taal.txt");
    if let Ok(s) = std::fs::read_to_string(&bestand) {
        let s = s.trim().to_lowercase();
        if s == "nl" || s == "en" {
            taal = s.clone();
            zet("taal", &s);
        }
        let _ = std::fs::remove_file(&bestand);
    }
    if taal != "nl" && taal != "en" {
        taal = if windows_taal_nl() { "nl".into() } else { "en".into() };
    }
    ENGELS.store(taal == "en", Ordering::Relaxed);
}

#[cfg(windows)]
fn windows_taal_nl() -> bool {
    use windows::Win32::Globalization::GetUserDefaultUILanguage;
    // 0x13 = Nederlands, 0x62 = Fries
    let id = unsafe { GetUserDefaultUILanguage() } & 0x3FF;
    id == 0x13 || id == 0x62
}

#[cfg(not(windows))]
fn windows_taal_nl() -> bool {
    true
}

// ---------------------------------------------------------------- [B02] mappen

pub fn programmamap() -> PathBuf {
    std::env::current_exe().ok().and_then(|p| p.parent().map(|p| p.to_path_buf())).unwrap_or_else(|| PathBuf::from("."))
}

static EIGEN_MAP: Mutex<Option<PathBuf>> = Mutex::new(None);

/// Voor de zelftest: een eigen map in plaats van %APPDATA%\Pally Bediening.
pub fn zet_eigen_map(p: PathBuf) {
    *EIGEN_MAP.lock().unwrap() = Some(p);
    *INSTELLINGEN.lock().unwrap() = None;
}

pub fn eigen_map() -> PathBuf {
    let m = EIGEN_MAP.lock().unwrap().clone().unwrap_or_else(|| {
        let basis = std::env::var("APPDATA").unwrap_or_else(|_| ".".into());
        PathBuf::from(basis).join(NAAM)
    });
    let _ = std::fs::create_dir_all(&m);
    m
}

// ---------------------------------------------------------------- [B03] instellingen

static INSTELLINGEN: Mutex<Option<BTreeMap<String, String>>> = Mutex::new(None);

fn instellingen_pad() -> PathBuf {
    eigen_map().join("instellingen.txt")
}

fn met_instellingen<R>(f: impl FnOnce(&mut BTreeMap<String, String>) -> R) -> R {
    let mut g = INSTELLINGEN.lock().unwrap();
    if g.is_none() {
        let mut m = BTreeMap::new();
        if let Ok(s) = std::fs::read_to_string(instellingen_pad()) {
            for regel in s.trim_start_matches('\u{feff}').lines() {
                if let Some((k, v)) = regel.split_once('=') {
                    m.insert(k.trim().to_string(), v.trim().to_string());
                }
            }
        }
        *g = Some(m);
    }
    f(g.as_mut().unwrap())
}

pub fn lees(sleutel: &str, standaard: &str) -> String {
    met_instellingen(|m| m.get(sleutel).cloned().unwrap_or_else(|| standaard.to_string()))
}

pub fn aan(sleutel: &str, standaard: bool) -> bool {
    let w = lees(sleutel, if standaard { "aan" } else { "uit" });
    matches!(w.as_str(), "aan" | "ja" | "1" | "true")
}

pub fn getal(sleutel: &str, standaard: i64) -> i64 {
    lees(sleutel, "").parse().unwrap_or(standaard)
}

pub fn zet(sleutel: &str, waarde: &str) {
    met_instellingen(|m| {
        m.insert(sleutel.to_string(), waarde.to_string());
        let mut s = String::from("\u{feff}");
        for (k, v) in m.iter() {
            s.push_str(&format!("{}={}\r\n", k, v));
        }
        if let Err(e) = veilig_schrijven(&instellingen_pad(), s.as_bytes()) {
            schrijf(&format!("FOUT bij instellingen bewaren: {}", e));
        }
    });
}

pub fn zet_aan(sleutel: &str, aan: bool) {
    zet(sleutel, if aan { "aan" } else { "uit" });
}

/// Veilig schrijven: eerst naar .nieuw, de oude versie wordt .vorige, dan pas het echte bestand.
pub fn veilig_schrijven(pad: &std::path::Path, inhoud: &[u8]) -> std::io::Result<()> {
    let nieuw = pad.with_extension("nieuw");
    {
        let mut f = std::fs::File::create(&nieuw)?;
        f.write_all(inhoud)?;
        f.sync_all()?;
    }
    if pad.exists() {
        let vorige = pad.with_extension("vorige");
        let _ = std::fs::remove_file(&vorige);
        let _ = std::fs::rename(pad, &vorige);
    }
    std::fs::rename(&nieuw, pad)
}

// ---------------------------------------------------------------- [B04] logboek

static LOG_SLOT: Mutex<()> = Mutex::new(());

pub fn logboek_pad() -> PathBuf {
    eigen_map().join("logboek.txt")
}

pub fn schrijf(tekst: &str) {
    let _g = LOG_SLOT.lock().unwrap();
    let pad = logboek_pad();
    if let Ok(m) = std::fs::metadata(&pad) {
        if m.len() > 2 * 1024 * 1024 {
            let oud = eigen_map().join("logboek-vorige.txt");
            let _ = std::fs::remove_file(&oud);
            let _ = std::fs::rename(&pad, &oud);
        }
    }
    let nieuw = !pad.exists();
    if let Ok(mut f) = std::fs::OpenOptions::new().create(true).append(true).open(&pad) {
        if nieuw {
            let _ = f.write_all("\u{feff}".as_bytes());
        }
        let regel = tekst.replace("\r\n", "\n").replace('\n', "\r\n    ");
        let _ = write!(f, "{}  {}\r\n", chrono::Local::now().format("%Y-%m-%d %H:%M:%S"), regel);
    }
}

pub fn fout(waar: &str, e: impl std::fmt::Display) {
    schrijf(&format!("FOUT bij {}: {}", waar, e));
}

// ---------------------------------------------------------------- [B05] versleutelen (DPAPI)

#[cfg(windows)]
pub fn versleutel(data: &[u8]) -> Option<Vec<u8>> {
    use windows::Win32::Foundation::{LocalFree, HLOCAL};
    use windows::Win32::Security::Cryptography::{CryptProtectData, CRYPT_INTEGER_BLOB};
    unsafe {
        let invoer = CRYPT_INTEGER_BLOB { cbData: data.len() as u32, pbData: data.as_ptr() as *mut u8 };
        let mut uit = CRYPT_INTEGER_BLOB::default();
        CryptProtectData(&invoer, None, None, None, None, 0, &mut uit).ok()?;
        let v = std::slice::from_raw_parts(uit.pbData, uit.cbData as usize).to_vec();
        let _ = LocalFree(HLOCAL(uit.pbData as _));
        Some(v)
    }
}

#[cfg(windows)]
pub fn ontsleutel(data: &[u8]) -> Option<Vec<u8>> {
    use windows::Win32::Foundation::{LocalFree, HLOCAL};
    use windows::Win32::Security::Cryptography::{CryptUnprotectData, CRYPT_INTEGER_BLOB};
    unsafe {
        let invoer = CRYPT_INTEGER_BLOB { cbData: data.len() as u32, pbData: data.as_ptr() as *mut u8 };
        let mut uit = CRYPT_INTEGER_BLOB::default();
        CryptUnprotectData(&invoer, None, None, None, None, 0, &mut uit).ok()?;
        let v = std::slice::from_raw_parts(uit.pbData, uit.cbData as usize).to_vec();
        let _ = LocalFree(HLOCAL(uit.pbData as _));
        Some(v)
    }
}

#[cfg(not(windows))]
pub fn versleutel(data: &[u8]) -> Option<Vec<u8>> {
    Some(data.to_vec())
}

#[cfg(not(windows))]
pub fn ontsleutel(data: &[u8]) -> Option<Vec<u8>> {
    Some(data.to_vec())
}

/// Lange tekst inkorten, maar de regels houden.
pub fn kort_regels(s: &str, max: usize) -> String {
    if s.chars().count() <= max { s.to_string() } else { s.chars().take(max).collect::<String>() + "\n..." }
}

/// Tekst inkorten (op tekens, niet op bytes), met ... erachter.
pub fn kort(s: &str, max: usize) -> String {
    let s = s.replace("\r", " ").replace('\n', " ");
    if s.chars().count() <= max { s } else { s.chars().take(max).collect::<String>() + "..." }
}
