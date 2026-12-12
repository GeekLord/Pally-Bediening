//! The foundation of Pally Bediening.
//! [B01] Language: Dutch (first language) and English: t("nl", "en").
//! [B02] Folders: %APPDATA%\Pally Bediening for settings, log and Pally's key.
//! [B03] Settings: instellingen.txt, one key=value per line, written safely (.nieuw, .vorige).
//! [B04] Diagnostics: fixed events, action names and outcomes, and counts. No payloads.
//!       Never in the log: Pally's key, passwords, or what is typed.
//! [B05] Encrypt with Windows (DPAPI), only for this user on this computer.

use std::collections::BTreeMap;
use std::io::Write;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, MutexGuard};

/// Jaap's version number (four parts). Cargo.toml has 0.0.1 (Cargo wants three parts).
pub const VERSIE: &str = "0.0.0.4";
pub const NAAM: &str = "Pally Bediening";
pub const MAKER_MAIL: &str = "jaap.wortel@gmail.com";

// ---------------------------------------------------------------- [B01] language

static ENGELS: AtomicBool = AtomicBool::new(false);

pub fn engels() -> bool {
    ENGELS.load(Ordering::Relaxed)
}

/// A string in the chosen language.
pub fn t(nl: &str, en: &str) -> String {
    if engels() { en.to_string() } else { nl.to_string() }
}

pub fn taalcode() -> &'static str {
    if engels() { "en" } else { "nl" }
}

/// Choose the language: from settings, from taal.txt (from the installer), or from Windows.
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
    // 0x13 = Dutch, 0x62 = Frisian
    let id = unsafe { GetUserDefaultUILanguage() } & 0x3FF;
    id == 0x13 || id == 0x62
}

#[cfg(not(windows))]
fn windows_taal_nl() -> bool {
    true
}

// ---------------------------------------------------------------- [B02] folders

pub fn programmamap() -> PathBuf {
    std::env::current_exe().ok().and_then(|p| p.parent().map(|p| p.to_path_buf())).unwrap_or_else(|| PathBuf::from("."))
}

static EIGEN_MAP: Mutex<Option<PathBuf>> = Mutex::new(None);

/// For the self-test: a private folder instead of %APPDATA%\Pally Bediening.
pub fn zet_eigen_map(p: PathBuf) {
    *slot(&EIGEN_MAP) = Some(p);
    *slot(&INSTELLINGEN) = None;
}

pub fn eigen_map() -> PathBuf {
    let m = slot(&EIGEN_MAP).clone().unwrap_or_else(|| {
        #[cfg(test)]
        return std::env::temp_dir().join(format!("pally-bediening-tests-{}", std::process::id()));
        #[cfg(not(test))]
        PathBuf::from(std::env::var("APPDATA").unwrap_or_else(|_| ".".into())).join(NAAM)
    });
    let _ = std::fs::create_dir_all(&m);
    m
}

// ---------------------------------------------------------------- [B03] settings

static INSTELLINGEN: Mutex<Option<BTreeMap<String, String>>> = Mutex::new(None);

/// Lock a mutex without crashing if a previous holder panicked (recover the poisoned lock).
pub fn slot<T>(m: &Mutex<T>) -> MutexGuard<'_, T> {
    m.lock().unwrap_or_else(|e| e.into_inner())
}

fn instellingen_pad() -> PathBuf {
    eigen_map().join("instellingen.txt")
}

fn met_instellingen<R>(f: impl FnOnce(&mut BTreeMap<String, String>) -> R) -> R {
    let mut g = slot(&INSTELLINGEN);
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
        if veilig_schrijven(&instellingen_pad(), s.as_bytes()).is_err() {
            fout("saving settings");
        }
    });
}

pub fn zet_aan(sleutel: &str, aan: bool) {
    zet(sleutel, if aan { "aan" } else { "uit" });
}

/// Safe write: first to .nieuw, the old file becomes .vorige, then the real file.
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

// ---------------------------------------------------------------- [B04] log

static LOG_SLOT: Mutex<()> = Mutex::new(());

pub fn logboek_pad() -> PathBuf {
    // Never append to or export the old logboek.txt: earlier builds could
    // include questions and file contents. Leave that file under user control.
    eigen_map().join("logboek-v2.txt")
}

pub fn lees_logboek() -> String {
    std::fs::read_to_string(logboek_pad()).unwrap_or_default()
}

// Only static event labels and numeric metadata cross the logging boundary.
// In particular, descriptions and failures from an external tool are not labels.
pub fn schrijf(tekst: &'static str) {
    logregel(tekst);
}

pub fn log_actie(naam: &'static str, uitkomst: &'static str) {
    logregel(&format!("Action: {naam} ({uitkomst})"));
}

pub fn log_getal(naam: &'static str, getal: usize) {
    logregel(&format!("{naam}: {getal}"));
}

pub fn fout(waar: &'static str) {
    logregel(&format!("ERROR at {waar}"));
}

fn logregel(tekst: &str) {
    let _g = slot(&LOG_SLOT);
    let pad = logboek_pad();
    if let Ok(m) = std::fs::metadata(&pad) {
        if m.len() > 2 * 1024 * 1024 {
            let oud = eigen_map().join("logboek-v2-vorige.txt");
            let _ = std::fs::remove_file(&oud);
            let _ = std::fs::rename(&pad, &oud);
        }
    }
    let nieuw = !pad.exists();
    if let Ok(mut f) = std::fs::OpenOptions::new().create(true).append(true).open(&pad) {
        if nieuw {
            let _ = write!(f, "\u{feff}{} {}\r\n", NAAM, VERSIE);
        }
        let regel = tekst.replace("\r\n", "\n").replace('\n', "\r\n    ");
        let _ = write!(f, "{}  {}\r\n", chrono::Local::now().format("%Y-%m-%d %H:%M:%S"), regel);
    }
}

// ---------------------------------------------------------------- [B05] encrypt (DPAPI)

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

/// Shorten long text, but keep the lines.
pub fn kort_regels(s: &str, max: usize) -> String {
    if s.chars().count() <= max { s.to_string() } else { s.chars().take(max).collect::<String>() + "\n..." }
}

/// Turn simple Markdown (headings, bold, block quotes) into plain text for the in-app viewer,
/// so a screen reader does not speak "#" or "**".
pub fn md_naar_tekst(s: &str) -> String {
    let mut uit = String::new();
    for regel in s.trim_start_matches('\u{feff}').lines() {
        let mut l = regel.trim_start();
        while l.starts_with('#') {
            l = l[1..].trim_start();
        }
        if let Some(r) = l.strip_prefix("> ") {
            l = r;
        }
        let mut schoon = l.replace("**", "");
        if let Some(r) = schoon.strip_prefix('>') {
            schoon = r.trim_start().to_string();
        }
        uit.push_str(&schoon);
        uit.push('\n');
    }
    uit
}

/// Shorten text (by characters, not bytes), with ... at the end.
pub fn kort(s: &str, max: usize) -> String {
    let s = s.replace("\r", " ").replace('\n', " ");
    if s.chars().count() <= max { s } else { s.chars().take(max).collect::<String>() + "..." }
}
