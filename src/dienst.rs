//! [D01] Werken op het inlogscherm en na een herstart (Jaaps wens, 7 dec 2026).
//! Zelfde opzet als de service in Jaaps eigen Computer Afstandsbediening (en zoals AnyDesk en TeamViewer het doen):
//! - De service "PallyBediening" draait als SYSTEM en start met Windows, al voordat iemand inlogt.
//!   Het programma staat daarvoor in Program Files, zodat een gewone gebruiker het niet kan vervangen.
//! - De service start een hulpje (dezelfde exe met --beveiligd) als SYSTEM in de sessie van wie achter de computer
//!   zit, op het beveiligde bureaublad (winsta0\winlogon). Alleen zo'n hulpje mag toetsen geven op het inlogscherm,
//!   het vergrendelscherm en bij beheerdersvragen (UAC).
//! - Draait het gewone programma niet (niemand ingelogd, of net herstart), dan vraagt het hulpje Pally elke minuut
//!   of er iets via WhatsApp is gevraagd, met maar een paar opdrachten (zie gesprek::OP_INLOGSCHERM). Met sign_in
//!   typt het hulpje het Windows-wachtwoord dat Jaap op de computer heeft bewaard; Pally ziet dat wachtwoord nooit.
//! - Het gewone programma praat met de service via een named pipe: het geeft de koppeling met Pally, de instellingen
//!   en het wachtwoord door, en vraagt toetsen op een beveiligd scherm. De service accepteert alleen dezelfde exe
//!   (zelfde SHA-256 als die in Program Files).
//! - Alles van de service staat in C:\ProgramData\Pally Bediening, alleen voor SYSTEM en beheerders, versleuteld
//!   met DPAPI van SYSTEM.

use crate::basis::{self, t};
use serde::{Deserialize, Serialize};
use std::io::{BufRead, BufReader, Write};
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};
use std::sync::{mpsc, Arc, Mutex};
use std::time::{Duration, Instant};
use windows::core::{HSTRING, PCWSTR, PWSTR};
use windows::Win32::Foundation::{CloseHandle, HANDLE, HANDLE_FLAG_INHERIT, HWND, INVALID_HANDLE_VALUE};

pub const DIENST_NAAM: &str = "PallyBediening";
const DIENST_TITEL: &str = "Pally Bediening (inlogscherm)";
const PIJP: &str = r"\\.\pipe\PallyBediening-dienst";

/// Eén JSON-regel per bericht, tussen programma, service en hulpje.
#[derive(Serialize, Deserialize, Clone, Default, Debug)]
#[serde(default)]
pub struct Bericht {
    pub t: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub tekst: String,
}

impl Bericht {
    fn nieuw(t: &str, tekst: &str) -> Bericht {
        Bericht { t: t.into(), tekst: tekst.into() }
    }
    fn regel(&self) -> String {
        let mut s = serde_json::to_string(self).unwrap_or_default();
        s.push('\n');
        s
    }
}

// ==================================================================== mappen

/// Waar de service staat: C:\Program Files\Pally Bediening.
pub fn programma_map() -> PathBuf {
    PathBuf::from(std::env::var("ProgramW6432").or_else(|_| std::env::var("ProgramFiles")).unwrap_or_else(|_| r"C:\Program Files".into())).join("Pally Bediening")
}

pub fn dienst_exe() -> PathBuf {
    programma_map().join("PallyBediening.exe")
}

/// C:\ProgramData\Pally Bediening (alleen SYSTEM en beheerders).
pub fn data_map() -> PathBuf {
    PathBuf::from(std::env::var("ProgramData").unwrap_or_else(|_| r"C:\ProgramData".into())).join("Pally Bediening")
}

fn hash_bestand(p: &std::path::Path) -> Option<Vec<u8>> {
    let b = std::fs::read(p).ok()?;
    Some(ring::digest::digest(&ring::digest::SHA256, &b).as_ref().to_vec())
}

fn wachtwoord_pad() -> PathBuf {
    data_map().join("inlog.dat")
}

/// Alleen in de service en het hulpje (SYSTEM): het bewaarde Windows-wachtwoord.
fn lees_wachtwoord() -> Option<String> {
    let b = std::fs::read(wachtwoord_pad()).ok()?;
    let b = basis::ontsleutel(&b)?;
    String::from_utf8(b).ok().filter(|s| !s.is_empty())
}

// ==================================================================== installeren (als beheerder)

mod scm {
    use super::*;
    use windows::Win32::System::Services::*;

    pub struct Sc(pub SC_HANDLE);
    impl Drop for Sc {
        fn drop(&mut self) {
            unsafe {
                let _ = CloseServiceHandle(self.0);
            }
        }
    }

    pub fn beheer(toegang: u32) -> Result<Sc, String> {
        unsafe { OpenSCManagerW(PCWSTR::null(), PCWSTR::null(), toegang).map(Sc).map_err(|e| format!("Servicebeheer kan niet worden geopend: {e}")) }
    }

    pub fn open(toegang: u32) -> Result<Sc, String> {
        let m = beheer(SC_MANAGER_CONNECT)?;
        unsafe { OpenServiceW(m.0, &HSTRING::from(DIENST_NAAM), toegang).map(Sc).map_err(|e| e.to_string()) }
    }

    pub fn status(s: &Sc) -> Option<SERVICE_STATUS_CURRENT_STATE> {
        let mut st = SERVICE_STATUS::default();
        unsafe { QueryServiceStatus(s.0, &mut st).ok()? };
        Some(st.dwCurrentState)
    }

    pub fn stop(s: &Sc) {
        let mut st = SERVICE_STATUS::default();
        unsafe {
            let _ = ControlService(s.0, SERVICE_CONTROL_STOP, &mut st);
        }
        for _ in 0..50 {
            if status(s) == Some(SERVICE_STOPPED) {
                break;
            }
            std::thread::sleep(Duration::from_millis(200));
        }
    }
}

/// Is de service geïnstalleerd?
pub fn geinstalleerd() -> bool {
    use windows::Win32::System::Services::SERVICE_QUERY_STATUS;
    scm::open(SERVICE_QUERY_STATUS).is_ok()
}

/// Vraagt Windows om beheerdersrechten (Jaap beantwoordt die vraag zelf) en installeert of verwijdert de service.
pub fn vraag_installeren(installeren: bool) -> bool {
    use windows::Win32::UI::Shell::ShellExecuteW;
    use windows::Win32::UI::WindowsAndMessaging::SW_HIDE;
    let Ok(exe) = std::env::current_exe() else { return false };
    let opdracht = if installeren { "--installeer-dienst" } else { "--verwijder-dienst" };
    let r = unsafe { ShellExecuteW(HWND::default(), &HSTRING::from("runas"), &HSTRING::from(exe.as_os_str()), &HSTRING::from(opdracht), PCWSTR::null(), SW_HIDE) };
    r.0 as isize > 32
}

fn verborgen(programma: &str, args: &[&str]) -> bool {
    use std::os::windows::process::CommandExt;
    std::process::Command::new(programma).args(args).creation_flags(0x0800_0000).status().map(|s| s.success()).unwrap_or(false)
}

/// --installeer-dienst (als beheerder): exe naar Program Files, gegevensmap afschermen, service aanmaken en starten.
pub fn installeer() -> Result<(), String> {
    use windows::Win32::System::Services::*;
    let bron = std::env::current_exe().map_err(|e| e.to_string())?;
    let doel = dienst_exe();
    let bestaand = scm::open(SERVICE_STOP | SERVICE_QUERY_STATUS | SERVICE_START).ok();
    if let Some(s) = &bestaand {
        scm::stop(s);
        stop_hulpjes();
    }
    std::fs::create_dir_all(programma_map()).map_err(|e| format!("De map {} kan niet worden gemaakt: {e}", programma_map().display()))?;
    if bron != doel {
        let mut laatste = None;
        for _ in 0..20 {
            match std::fs::copy(&bron, &doel) {
                Ok(_) => {
                    laatste = None;
                    break;
                }
                Err(e) => {
                    laatste = Some(e);
                    std::thread::sleep(Duration::from_millis(300));
                }
            }
        }
        if let Some(e) = laatste {
            return Err(format!("Het programma kan niet naar {} worden gekopieerd: {e}", doel.display()));
        }
    }
    // De gegevensmap: alleen SYSTEM (S-1-5-18) en beheerders (S-1-5-32-544).
    let data = data_map();
    std::fs::create_dir_all(&data).map_err(|e| e.to_string())?;
    let d = data.display().to_string();
    if !verborgen("icacls", &[&d, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F"]) {
        return Err(format!("De map {} kan niet worden afgeschermd.", d));
    }
    let s = match bestaand {
        Some(s) => s,
        None => {
            let m = scm::beheer(SC_MANAGER_CREATE_SERVICE | SC_MANAGER_CONNECT)?;
            let pad = format!("\"{}\" --dienst", doel.display());
            let h = unsafe {
                CreateServiceW(
                    m.0,
                    &HSTRING::from(DIENST_NAAM),
                    &HSTRING::from(DIENST_TITEL),
                    SERVICE_ALL_ACCESS,
                    SERVICE_WIN32_OWN_PROCESS,
                    SERVICE_AUTO_START,
                    SERVICE_ERROR_NORMAL,
                    &HSTRING::from(pad),
                    PCWSTR::null(),
                    None,
                    PCWSTR::null(),
                    PCWSTR::null(),
                    PCWSTR::null(),
                )
            }
            .map_err(|e| format!("De service kan niet worden aangemaakt: {e}"))?;
            scm::Sc(h)
        }
    };
    // Na een fout vanzelf opnieuw starten (na 10 seconden, steeds weer).
    verborgen("sc", &["failure", DIENST_NAAM, "reset=", "86400", "actions=", "restart/10000/restart/10000/restart/60000"]);
    unsafe { StartServiceW(s.0, None) }.map_err(|e| format!("De service start niet: {e}"))?;
    Ok(())
}

/// --verwijder-dienst (als beheerder): ook het bewaarde wachtwoord en de koppeling gaan weg.
pub fn verwijder() -> Result<(), String> {
    use windows::Win32::System::Services::*;
    let s = scm::open(SERVICE_STOP | SERVICE_QUERY_STATUS | 0x10000 /* DELETE */)?;
    scm::stop(&s);
    stop_hulpjes();
    unsafe { DeleteService(s.0) }.map_err(|e| format!("De service kan niet worden verwijderd: {e}"))?;
    drop(s);
    std::thread::sleep(Duration::from_millis(500));
    let _ = std::fs::remove_file(dienst_exe());
    let _ = std::fs::remove_dir(programma_map());
    let _ = std::fs::remove_dir_all(data_map());
    Ok(())
}

/// Hulpjes die nog draaien (uit Program Files) stoppen, zodat het bestand vervangen kan worden.
fn stop_hulpjes() {
    use windows::Win32::System::Diagnostics::ToolHelp::{CreateToolhelp32Snapshot, Process32FirstW, Process32NextW, PROCESSENTRY32W, TH32CS_SNAPPROCESS};
    use windows::Win32::System::Threading::{OpenProcess, QueryFullProcessImageNameW, TerminateProcess, PROCESS_NAME_WIN32, PROCESS_QUERY_LIMITED_INFORMATION, PROCESS_TERMINATE};
    let doel = dienst_exe().to_string_lossy().to_lowercase();
    unsafe {
        let Ok(snap) = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) else { return };
        let mut e = PROCESSENTRY32W { dwSize: std::mem::size_of::<PROCESSENTRY32W>() as u32, ..Default::default() };
        let mut ok = Process32FirstW(snap, &mut e).is_ok();
        while ok {
            if let Ok(p) = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_TERMINATE, false, e.th32ProcessID) {
                let mut buf = [0u16; 1024];
                let mut n = buf.len() as u32;
                if QueryFullProcessImageNameW(p, PROCESS_NAME_WIN32, PWSTR(buf.as_mut_ptr()), &mut n).is_ok()
                    && String::from_utf16_lossy(&buf[..n as usize]).to_lowercase() == doel
                    && e.th32ProcessID != std::process::id()
                {
                    let _ = TerminateProcess(p, 0);
                }
                let _ = CloseHandle(p);
            }
            ok = Process32NextW(snap, &mut e).is_ok();
        }
        let _ = CloseHandle(snap);
    }
}

// ==================================================================== de service zelf (--dienst)

static STOPPEN: AtomicBool = AtomicBool::new(false);
static STATUS: Mutex<isize> = Mutex::new(0);

/// Wordt door Windows gestart met --dienst.
pub fn draai_dienst() {
    use windows::Win32::System::Services::*;
    let mut naam: Vec<u16> = DIENST_NAAM.encode_utf16().chain(std::iter::once(0)).collect();
    let tabel = [
        SERVICE_TABLE_ENTRYW { lpServiceName: PWSTR(naam.as_mut_ptr()), lpServiceProc: Some(dienst_main) },
        SERVICE_TABLE_ENTRYW { lpServiceName: PWSTR::null(), lpServiceProc: None },
    ];
    unsafe {
        let _ = StartServiceCtrlDispatcherW(tabel.as_ptr());
    }
}

fn zet_status(toestand: windows::Win32::System::Services::SERVICE_STATUS_CURRENT_STATE) {
    use windows::Win32::System::Services::*;
    let h = *STATUS.lock().unwrap();
    if h == 0 {
        return;
    }
    let st = SERVICE_STATUS {
        dwServiceType: SERVICE_WIN32_OWN_PROCESS,
        dwCurrentState: toestand,
        dwControlsAccepted: if toestand == SERVICE_RUNNING { SERVICE_ACCEPT_STOP | SERVICE_ACCEPT_SHUTDOWN } else { 0 },
        dwWin32ExitCode: 0,
        dwServiceSpecificExitCode: 0,
        dwCheckPoint: 0,
        dwWaitHint: 3000,
    };
    unsafe {
        let _ = SetServiceStatus(SERVICE_STATUS_HANDLE(h as _), &st);
    }
}

unsafe extern "system" fn dienst_handler(control: u32, _: u32, _: *mut core::ffi::c_void, _: *mut core::ffi::c_void) -> u32 {
    use windows::Win32::System::Services::*;
    if control == SERVICE_CONTROL_STOP || control == SERVICE_CONTROL_SHUTDOWN {
        STOPPEN.store(true, Ordering::SeqCst);
        zet_status(SERVICE_STOP_PENDING);
    }
    0
}

/// De map van de service en het hulpje: koppeling, instellingen en logboek van SYSTEM.
fn gebruik_data_map() {
    let _ = std::fs::create_dir_all(data_map());
    basis::zet_eigen_map(data_map());
}

unsafe extern "system" fn dienst_main(_: u32, _: *mut PWSTR) {
    use windows::Win32::System::Services::*;
    match RegisterServiceCtrlHandlerExW(&HSTRING::from(DIENST_NAAM), Some(dienst_handler), None) {
        Ok(h) => *STATUS.lock().unwrap() = h.0 as isize,
        Err(_) => return,
    }
    zet_status(SERVICE_RUNNING);
    gebruik_data_map();
    basis::schrijf(&format!("Service gestart (versie {}).", basis::VERSIE));
    let dienst = Arc::new(Dienst::nieuw());
    {
        let d = dienst.clone();
        std::thread::spawn(move || d.pijp_lus());
    }
    dienst.hulpje_lus();
    dienst.stop_hulpje();
    basis::schrijf("Service gestopt.");
    zet_status(SERVICE_STOPPED);
}

struct Hulpje {
    proces: HANDLE,
    sessie: u32,
    invoer: std::fs::File,
}

struct Dienst {
    hulpje: Mutex<Option<Hulpje>>,
    /// Hoeveel gewone programma's verbonden zijn (dus iemand is ingelogd en het programma draait).
    programma_aanwezig: AtomicU32,
    /// Wat het hulpje nu moet doen: Pally vragen (true) of wachten.
    hulpje_vraagt: AtomicBool,
    eigen_hash: Option<Vec<u8>>,
}

// HANDLE is een ruwe pointer; de service gebruikt hem alleen achter een Mutex.
unsafe impl Send for Dienst {}
unsafe impl Sync for Dienst {}

impl Dienst {
    fn nieuw() -> Dienst {
        Dienst {
            hulpje: Mutex::new(None),
            programma_aanwezig: AtomicU32::new(0),
            hulpje_vraagt: AtomicBool::new(false),
            eigen_hash: std::env::current_exe().ok().and_then(|p| hash_bestand(&p)),
        }
    }

    fn naar_hulpje(&self, b: &Bericht) -> bool {
        let mut h = self.hulpje.lock().unwrap();
        match h.as_mut() {
            Some(h) => h.invoer.write_all(b.regel().as_bytes()).and_then(|_| h.invoer.flush()).is_ok(),
            None => false,
        }
    }

    /// Zorgt dat het hulpje draait in de sessie van wie achter de computer zit, en zegt of het Pally moet vragen.
    fn hulpje_lus(&self) {
        use windows::Win32::System::RemoteDesktop::WTSGetActiveConsoleSessionId;
        use windows::Win32::System::Threading::GetExitCodeProcess;
        let mut laatst_gezegd = Instant::now();
        while !STOPPEN.load(Ordering::SeqCst) {
            let sessie = unsafe { WTSGetActiveConsoleSessionId() };
            let opnieuw = {
                let h = self.hulpje.lock().unwrap();
                match h.as_ref() {
                    None => true,
                    Some(h) => {
                        let mut code = 0u32;
                        let leeft = unsafe { GetExitCodeProcess(h.proces, &mut code) }.is_ok() && code == 259;
                        !leeft || h.sessie != sessie
                    }
                }
            };
            if opnieuw && sessie != 0xFFFF_FFFF {
                self.stop_hulpje();
                match start_hulpje(sessie) {
                    Ok(h) => {
                        basis::schrijf(&format!("Hulpje gestart in sessie {sessie}."));
                        *self.hulpje.lock().unwrap() = Some(h);
                    }
                    Err(e) => basis::fout("Service: hulpje starten", e),
                }
            }
            // Pally vragen als het gewone programma er niet is, Pally gekoppeld is en "op afstand" aan staat.
            basis::zet_eigen_map(data_map()); // instellingen opnieuw lezen
            let moet = self.programma_aanwezig.load(Ordering::SeqCst) == 0 && crate::pally::gekoppeld() && crate::gesprek::afstand_aan();
            if moet != self.hulpje_vraagt.load(Ordering::SeqCst) || laatst_gezegd.elapsed() > Duration::from_secs(60) {
                if self.naar_hulpje(&Bericht::nieuw("rol", if moet { "vragen" } else { "wachten" })) {
                    if moet != self.hulpje_vraagt.swap(moet, Ordering::SeqCst) {
                        basis::schrijf(if moet {
                            "Het gewone programma draait niet: het hulpje vraagt Pally nu zelf om opdrachten."
                        } else {
                            "Het gewone programma draait (of Pally is niet gekoppeld): het hulpje wacht."
                        });
                    }
                    laatst_gezegd = Instant::now();
                }
            }
            std::thread::sleep(Duration::from_secs(2));
        }
    }

    fn stop_hulpje(&self) {
        use windows::Win32::System::Threading::TerminateProcess;
        if let Some(h) = self.hulpje.lock().unwrap().take() {
            unsafe {
                let _ = TerminateProcess(h.proces, 0);
                let _ = CloseHandle(h.proces);
            }
        }
        self.hulpje_vraagt.store(false, Ordering::SeqCst);
    }

    fn pijp_lus(self: Arc<Self>) {
        while !STOPPEN.load(Ordering::SeqCst) {
            match maak_pijp() {
                Ok(h) => {
                    let d = self.clone();
                    let ruw = h.0 as isize;
                    std::thread::spawn(move || d.behandel_programma(HANDLE(ruw as _)));
                }
                Err(e) => {
                    basis::fout("Service: wachten op het programma", e);
                    std::thread::sleep(Duration::from_secs(5));
                }
            }
        }
    }

    fn behandel_programma(&self, h: HANDLE) {
        use std::os::windows::io::FromRawHandle;
        let client = client_exe(h);
        let goed = match (&client, &self.eigen_hash) {
            (Some(p), Some(eigen)) => hash_bestand(p).as_ref() == Some(eigen),
            _ => false,
        };
        let bestand = unsafe { std::fs::File::from_raw_handle(h.0) };
        if !goed {
            basis::schrijf("Service: een programma dat niet dezelfde versie is, probeerde met de service te praten; geweigerd.");
            let mut b = bestand;
            let _ = b.write_all(Bericht::nieuw("andere_versie", "").regel().as_bytes());
            return;
        }
        let Ok(mut schrijver) = bestand.try_clone() else { return };
        self.programma_aanwezig.fetch_add(1, Ordering::SeqCst);
        let _ = schrijver.write_all(Bericht::nieuw("welkom", "").regel().as_bytes());
        for regel in BufReader::new(bestand).lines() {
            let Ok(regel) = regel else { break };
            let Ok(b) = serde_json::from_str::<Bericht>(&regel) else { continue };
            let antwoord = self.behandel(&b);
            if schrijver.write_all(antwoord.regel().as_bytes()).is_err() {
                break;
            }
        }
        self.programma_aanwezig.fetch_sub(1, Ordering::SeqCst);
    }

    /// Eén vraag van het gewone programma. Wat er binnenkomt (wachtwoord, sleutel, tekst) komt nooit in het logboek.
    fn behandel(&self, b: &Bericht) -> Bericht {
        let ok = |tekst: &str| Bericht::nieuw("ok", tekst);
        let fout = |tekst: &str| Bericht::nieuw("fout", tekst);
        match b.t.as_str() {
            "sleutel" => {
                // De koppeling met Pally: de nieuwste wint (het hulpje kan hem ook vernieuwd hebben).
                crate::pally::neem_over(&b.tekst);
                match crate::pally::als_tekst() {
                    Some(s) if s != b.tekst => ok(&s),
                    _ => ok(""),
                }
            }
            "ontkoppel" => {
                crate::pally::ontkoppel();
                ok("")
            }
            "instellingen" => {
                let pad = data_map().join("instellingen.txt");
                match basis::veilig_schrijven(&pad, b.tekst.as_bytes()) {
                    Ok(_) => {
                        basis::zet_eigen_map(data_map());
                        ok("")
                    }
                    Err(e) => fout(&e.to_string()),
                }
            }
            "wachtwoord" => {
                if b.tekst.is_empty() {
                    let _ = std::fs::remove_file(wachtwoord_pad());
                    basis::schrijf("Service: het bewaarde Windows-wachtwoord is weggehaald.");
                    return ok("");
                }
                match basis::versleutel(b.tekst.as_bytes()) {
                    Some(v) => match basis::veilig_schrijven(&wachtwoord_pad(), &v) {
                        Ok(_) => {
                            basis::schrijf("Service: een Windows-wachtwoord is bewaard (versleuteld).");
                            ok("")
                        }
                        Err(e) => fout(&e.to_string()),
                    },
                    None => fout("versleutelen lukt niet"),
                }
            }
            "status" => ok(if lees_wachtwoord().is_some() { "wachtwoord" } else { "" }),
            "toetsen" | "typ" | "inloggen" => {
                if self.naar_hulpje(b) {
                    ok("")
                } else {
                    fout("The helper on the secure screen is not running.")
                }
            }
            _ => fout("unknown"),
        }
    }
}

/// Een named pipe die alleen SYSTEM en ingelogde gebruikers kunnen openen; wacht tot er iemand verbindt.
fn maak_pijp() -> Result<HANDLE, String> {
    use windows::Win32::Security::Authorization::ConvertStringSecurityDescriptorToSecurityDescriptorW;
    use windows::Win32::Security::{PSECURITY_DESCRIPTOR, SECURITY_ATTRIBUTES};
    use windows::Win32::Storage::FileSystem::PIPE_ACCESS_DUPLEX;
    use windows::Win32::System::Pipes::{ConnectNamedPipe, CreateNamedPipeW, PIPE_READMODE_BYTE, PIPE_TYPE_BYTE, PIPE_UNLIMITED_INSTANCES, PIPE_WAIT};
    unsafe {
        let mut sd = PSECURITY_DESCRIPTOR::default();
        ConvertStringSecurityDescriptorToSecurityDescriptorW(&HSTRING::from("D:(A;;GA;;;SY)(A;;GRGW;;;IU)"), 1, &mut sd, None).map_err(|e| e.to_string())?;
        let sa = SECURITY_ATTRIBUTES { nLength: std::mem::size_of::<SECURITY_ATTRIBUTES>() as u32, lpSecurityDescriptor: sd.0, bInheritHandle: false.into() };
        let h = CreateNamedPipeW(&HSTRING::from(PIJP), PIPE_ACCESS_DUPLEX, PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT, PIPE_UNLIMITED_INSTANCES, 65536, 65536, 0, Some(&sa));
        if h == INVALID_HANDLE_VALUE || h.is_invalid() {
            return Err("De pijp kan niet worden gemaakt.".into());
        }
        if let Err(e) = ConnectNamedPipe(h, None) {
            // ERROR_PIPE_CONNECTED (535): er was al iemand; dat is goed.
            if e.code().0 as u32 & 0xFFFF != 535 {
                let _ = CloseHandle(h);
                return Err(e.to_string());
            }
        }
        Ok(h)
    }
}

/// Het programma aan de andere kant van de pijp.
fn client_exe(h: HANDLE) -> Option<PathBuf> {
    use windows::Win32::System::Pipes::GetNamedPipeClientProcessId;
    use windows::Win32::System::Threading::{OpenProcess, QueryFullProcessImageNameW, PROCESS_NAME_WIN32, PROCESS_QUERY_LIMITED_INFORMATION};
    unsafe {
        let mut pid = 0u32;
        GetNamedPipeClientProcessId(h, &mut pid).ok()?;
        let p = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid).ok()?;
        let mut buf = [0u16; 1024];
        let mut n = buf.len() as u32;
        let r = QueryFullProcessImageNameW(p, PROCESS_NAME_WIN32, PWSTR(buf.as_mut_ptr()), &mut n);
        let _ = CloseHandle(p);
        r.ok()?;
        Some(PathBuf::from(String::from_utf16_lossy(&buf[..n as usize])))
    }
}

/// Start het hulpje als SYSTEM in de gegeven sessie, op het beveiligde bureaublad, met een pijp als invoer.
fn start_hulpje(sessie: u32) -> Result<Hulpje, String> {
    use std::os::windows::io::FromRawHandle;
    use windows::Win32::Foundation::{SetHandleInformation, HANDLE_FLAGS};
    use windows::Win32::Security::{DuplicateTokenEx, SecurityImpersonation, SetTokenInformation, TokenPrimary, TokenSessionId, SECURITY_ATTRIBUTES, TOKEN_ALL_ACCESS};
    use windows::Win32::System::Pipes::CreatePipe;
    use windows::Win32::System::Threading::{CreateProcessAsUserW, GetCurrentProcess, OpenProcessToken, CREATE_NO_WINDOW, PROCESS_INFORMATION, STARTF_USESTDHANDLES, STARTUPINFOW};
    unsafe {
        let mut eigen = HANDLE::default();
        OpenProcessToken(GetCurrentProcess(), TOKEN_ALL_ACCESS, &mut eigen).map_err(|e| format!("token: {e}"))?;
        let mut token = HANDLE::default();
        let r = DuplicateTokenEx(eigen, TOKEN_ALL_ACCESS, None, SecurityImpersonation, TokenPrimary, &mut token);
        let _ = CloseHandle(eigen);
        r.map_err(|e| format!("token kopiëren: {e}"))?;
        let mut s = sessie;
        SetTokenInformation(token, TokenSessionId, &mut s as *mut u32 as *const _, 4).map_err(|e| format!("sessie: {e}"))?;

        let sa = SECURITY_ATTRIBUTES { nLength: std::mem::size_of::<SECURITY_ATTRIBUTES>() as u32, lpSecurityDescriptor: std::ptr::null_mut(), bInheritHandle: true.into() };
        let mut lees = HANDLE::default();
        let mut schrijf = HANDLE::default();
        CreatePipe(&mut lees, &mut schrijf, Some(&sa), 0).map_err(|e| format!("pijp: {e}"))?;
        let _ = SetHandleInformation(schrijf, HANDLE_FLAG_INHERIT.0, HANDLE_FLAGS(0));

        let exe = std::env::current_exe().map_err(|e| e.to_string())?;
        let mut opdracht: Vec<u16> = format!("\"{}\" --beveiligd", exe.display()).encode_utf16().chain(std::iter::once(0)).collect();
        let mut bureaublad: Vec<u16> = "winsta0\\winlogon".encode_utf16().chain(std::iter::once(0)).collect();
        let si = STARTUPINFOW {
            cb: std::mem::size_of::<STARTUPINFOW>() as u32,
            lpDesktop: PWSTR(bureaublad.as_mut_ptr()),
            dwFlags: STARTF_USESTDHANDLES,
            hStdInput: lees,
            ..Default::default()
        };
        let mut pi = PROCESS_INFORMATION::default();
        let r = CreateProcessAsUserW(token, PCWSTR::null(), PWSTR(opdracht.as_mut_ptr()), None, None, true, CREATE_NO_WINDOW, None, PCWSTR::null(), &si, &mut pi);
        let _ = CloseHandle(lees);
        let _ = CloseHandle(token);
        if let Err(e) = r {
            let _ = CloseHandle(schrijf);
            return Err(format!("starten: {e}"));
        }
        let _ = CloseHandle(pi.hThread);
        Ok(Hulpje { proces: pi.hProcess, sessie, invoer: std::fs::File::from_raw_handle(schrijf.0) })
    }
}

// ==================================================================== in het gewone programma: praten met de service

struct Verbinding {
    schrijver: std::fs::File,
    lezer: BufReader<std::fs::File>,
}

static VERBINDING: Mutex<Option<Verbinding>> = Mutex::new(None);
static MET_DIENST: AtomicBool = AtomicBool::new(false);

/// Is de service er en mag dit programma ermee praten?
pub fn verbonden() -> bool {
    MET_DIENST.load(Ordering::SeqCst)
}

/// Eén vraag aan de service; het antwoord komt meteen terug.
fn vraag_dienst(b: &Bericht) -> Result<Bericht, String> {
    let mut g = VERBINDING.lock().unwrap();
    let Some(v) = g.as_mut() else { return Err(t("De service voor het inlogscherm draait niet.", "The sign-in screen service is not running.")) };
    let mut regel = String::new();
    let r = v.schrijver.write_all(b.regel().as_bytes()).and_then(|_| v.lezer.read_line(&mut regel));
    match r {
        Ok(n) if n > 0 => serde_json::from_str::<Bericht>(&regel).map_err(|e| e.to_string()),
        _ => {
            *g = None;
            MET_DIENST.store(false, Ordering::SeqCst);
            Err(t("De verbinding met de service is weg.", "The connection to the service is lost."))
        }
    }
}

/// Stuurt toetsen ("toetsen"), tekst ("typ") of "inloggen" naar het hulpje op het beveiligde scherm.
pub fn stuur(soort: &str, tekst: &str) -> Result<(), String> {
    let a = vraag_dienst(&Bericht::nieuw(soort, tekst))?;
    if a.t == "ok" {
        Ok(())
    } else if a.tekst == "no_password" {
        Err("No Windows password is saved on this computer. The user can save it in Pally Bediening: menu Settings, Sign-in screen.".into())
    } else {
        Err(a.tekst)
    }
}

/// Het Windows-wachtwoord bewaren in de service (leeg = weghalen). Gaat alleen door de beveiligde pijp.
pub fn bewaar_wachtwoord(wachtwoord: &str) -> Result<(), String> {
    let a = vraag_dienst(&Bericht::nieuw("wachtwoord", wachtwoord))?;
    if a.t == "ok" { Ok(()) } else { Err(a.tekst) }
}

/// Heeft de service een wachtwoord bewaard? (None = weet het niet, geen service)
pub fn heeft_wachtwoord() -> Option<bool> {
    vraag_dienst(&Bericht::nieuw("status", "")).ok().map(|a| a.tekst == "wachtwoord")
}

/// Na ontkoppelen in het programma: ook in de service.
pub fn ontkoppel() {
    let _ = vraag_dienst(&Bericht::nieuw("ontkoppel", ""));
}

/// Geeft de koppeling en de instellingen aan de service, en neemt een nieuwere koppeling terug.
fn deel_alles() -> Result<(), String> {
    if let Some(s) = crate::pally::als_tekst() {
        let a = vraag_dienst(&Bericht::nieuw("sleutel", &s))?;
        if a.t == "ok" && !a.tekst.is_empty() && crate::pally::neem_over(&a.tekst) {
            basis::schrijf("De nieuwere koppeling met Pally van de service overgenomen.");
        }
    }
    let inst = std::fs::read_to_string(basis::eigen_map().join("instellingen.txt")).unwrap_or_default();
    vraag_dienst(&Bericht::nieuw("instellingen", &inst))?;
    Ok(())
}

/// Start het praten met de service (op de achtergrond): elke 20 seconden de koppeling en instellingen doorgeven.
pub fn start_koppeling() {
    std::thread::Builder::new()
        .name("service".into())
        .spawn(move || {
            let mut andere_versie_gemeld = false;
            loop {
                if !verbonden() {
                    if !geinstalleerd() {
                        std::thread::sleep(Duration::from_secs(30));
                        continue;
                    }
                    let Ok(pijp) = std::fs::OpenOptions::new().read(true).write(true).open(PIJP) else {
                        std::thread::sleep(Duration::from_secs(5));
                        continue;
                    };
                    let Ok(schrijver) = pijp.try_clone() else { continue };
                    let mut lezer = BufReader::new(pijp);
                    let mut eerste = String::new();
                    if lezer.read_line(&mut eerste).is_err() || eerste.contains("andere_versie") {
                        if !andere_versie_gemeld && eerste.contains("andere_versie") {
                            andere_versie_gemeld = true;
                            basis::schrijf("De service hoort bij een andere versie. Zet Werken op het inlogscherm opnieuw aan.");
                        }
                        std::thread::sleep(Duration::from_secs(60));
                        continue;
                    }
                    *VERBINDING.lock().unwrap() = Some(Verbinding { schrijver, lezer });
                    MET_DIENST.store(true, Ordering::SeqCst);
                    basis::schrijf("Verbonden met de service: het inlogscherm, het vergrendelscherm en beheerdersvragen zijn te bedienen.");
                }
                if let Err(e) = deel_alles() {
                    basis::schrijf(&format!("Service: {}", e));
                }
                std::thread::sleep(Duration::from_secs(20));
            }
        })
        .ok();
}

/// Staat er een beveiligd scherm voor (inlogscherm, vergrendelscherm of een beheerdersvraag)?
pub fn beveiligd_scherm() -> bool {
    use windows::Win32::System::StationsAndDesktops::{CloseDesktop, GetUserObjectInformationW, OpenInputDesktop, DESKTOP_CONTROL_FLAGS, DESKTOP_READOBJECTS, UOI_NAME};
    unsafe {
        let Ok(d) = OpenInputDesktop(DESKTOP_CONTROL_FLAGS(0), false, DESKTOP_READOBJECTS) else { return true };
        let mut buf = [0u16; 64];
        let mut n = 0u32;
        let ok = GetUserObjectInformationW(HANDLE(d.0), UOI_NAME, Some(buf.as_mut_ptr() as *mut _), (buf.len() * 2) as u32, Some(&mut n)).is_ok();
        let _ = CloseDesktop(d);
        if !ok {
            return true;
        }
        let naam = String::from_utf16_lossy(&buf[..(n as usize / 2).saturating_sub(1).min(buf.len())]);
        !naam.eq_ignore_ascii_case("Default")
    }
}

/// De opdracht sign_in. In het hulpje: zelf inloggen. In het gewone programma: via de service, als het scherm vergrendeld is.
pub fn log_in() -> Result<String, String> {
    if crate::gesprek::INLOGSCHERM.load(Ordering::SeqCst) {
        // Geen bewaard wachtwoord: dan heeft deze gebruiker (zoals Jaap) geen Windows-wachtwoord; gewoon Enter.
        let w = lees_wachtwoord().unwrap_or_default();
        typ_wachtwoord(&w);
        return Ok(if w.is_empty() {
            "Pressed Enter on the sign-in screen (no Windows password is saved, so the account has none). Wait about 30 seconds, then read_window: if the sign-in screen asks for a password, tell the user to save it in Pally Bediening (menu Settings, Sign-in screen)."
        } else {
            "Typed the saved password and pressed Enter. Wait about 30 seconds, then the user is signed in and the normal program starts."
        }
        .into());
    }
    if !beveiligd_scherm() {
        return Ok("The user is already signed in and the computer is not locked.".into());
    }
    if !verbonden() {
        return Err("The computer is locked, and the sign-in screen service is not on. The user must sign in themself.".into());
    }
    stuur("inloggen", "")?;
    Ok("Typed the saved password on the lock screen and pressed Enter.".into())
}

/// Op het inlogscherm: het gordijn weg (Ctrl), het vak leegmaken, wachtwoord typen (leeg = geen wachtwoord), Enter.
fn typ_wachtwoord(w: &str) {
    volg_invoer();
    let _ = crate::computer::druk("ctrl");
    std::thread::sleep(Duration::from_millis(1500));
    volg_invoer();
    if !w.is_empty() {
        let _ = crate::computer::druk("ctrl+a");
        crate::computer::typ_tekst(w);
    }
    std::thread::sleep(Duration::from_millis(200));
    let _ = crate::computer::druk("enter");
}

/// Deze draad naar het bureaublad dat nu invoer krijgt (inlogscherm, vergrendelscherm of beheerdersvraag).
fn volg_invoer() {
    use windows::Win32::System::StationsAndDesktops::{OpenInputDesktop, SetThreadDesktop, DESKTOP_ACCESS_FLAGS, DESKTOP_CONTROL_FLAGS};
    unsafe {
        // GENERIC_ALL: nodig om toetsen in te voeren op het beveiligde bureaublad. Het handvat blijft open zolang de draad het gebruikt.
        if let Ok(d) = OpenInputDesktop(DESKTOP_CONTROL_FLAGS(0), false, DESKTOP_ACCESS_FLAGS(0x1000_0000)) {
            let _ = SetThreadDesktop(d);
        }
    }
}

// ==================================================================== het hulpje (--beveiligd)

/// Het hulpje: SYSTEM, op het beveiligde bureaublad. Voert toetsen uit van het gewone programma, en vraagt Pally
/// zelf om opdrachten als de service dat zegt (niemand ingelogd).
pub fn draai_hulpje() {
    gebruik_data_map();
    crate::gesprek::INLOGSCHERM.store(true, Ordering::SeqCst);
    basis::schrijf("Hulpje gestart op het beveiligde bureaublad.");
    let vragen = Arc::new(AtomicBool::new(false));
    // Toetsen en tekst van het gewone programma, op een eigen draad (zonder vensters, zodat hij van bureaublad kan wisselen).
    let (tx, rx) = mpsc::channel::<Bericht>();
    std::thread::spawn(move || {
        while let Ok(b) = rx.recv() {
            volg_invoer();
            if matches!(b.t.as_str(), "toetsen" | "typ") && crate::computer::uac_open() && !basis::aan("beheerdersvragen", false) {
                basis::schrijf("Hulpje: toetsen voor een beheerdersvraag geweigerd (instelling staat uit).");
                continue;
            }
            match b.t.as_str() {
                "toetsen" => {
                    let _ = crate::computer::druk(&b.tekst);
                }
                "typ" => crate::computer::typ_tekst(&b.tekst),
                "inloggen" => {
                    typ_wachtwoord(&lees_wachtwoord().unwrap_or_default());
                    basis::schrijf("Hulpje: inloggen op het vergrendelscherm (gevraagd door het programma).");
                }
                _ => {}
            }
        }
    });
    {
        let vragen = vragen.clone();
        std::thread::spawn(move || vraag_lus(vragen));
    }
    let stdin = std::io::stdin();
    for regel in stdin.lock().lines() {
        let Ok(regel) = regel else { break };
        let Ok(b) = serde_json::from_str::<Bericht>(&regel) else { continue };
        if b.t == "rol" {
            vragen.store(b.tekst == "vragen", Ordering::SeqCst);
        } else {
            let _ = tx.send(b);
        }
    }
    basis::schrijf("Hulpje gestopt.");
}

/// Zolang niemand is ingelogd: Pally regelmatig vragen of er via WhatsApp iets is gevraagd.
fn vraag_lus(vragen: Arc<AtomicBool>) {
    use crate::gesprek::{self, Gesprek, Herkomst, Keuze, Wie};
    let mut recent: Vec<(String, Instant)> = vec![];
    let mut sinds: Option<chrono::DateTime<chrono::Local>> = None;
    let mut volgende = Instant::now() + Duration::from_secs(20);
    let g = Gesprek {
        pally: Arc::new(crate::pally::Pally),
        stop: Arc::new(AtomicBool::new(false)),
        toon: Box::new(|wie: Wie, tekst: &str| {
            if wie == Wie::Computer {
                basis::schrijf(&format!("Hulpje: {}", basis::kort(tekst, 200)));
            }
        }),
        melding: Box::new(|_: &str| {}),
        // Op afstand vraagt niemand toestemming op het scherm: de instelling afstandtoestemming beslist.
        vraag: Box::new(|_, _, _| Keuze::Nee),
    };
    loop {
        std::thread::sleep(Duration::from_secs(1));
        if !vragen.load(Ordering::SeqCst) {
            sinds = None;
            continue;
        }
        if Instant::now() < volgende {
            continue;
        }
        basis::zet_eigen_map(data_map());
        volgende = Instant::now() + Duration::from_secs(gesprek::afstand_interval());
        let nu = chrono::Local::now();
        let stop = AtomicBool::new(false);
        let antwoord = match crate::pally::Bron::stuur(&crate::pally::Pally, &gesprek::afstand_vraag(sinds), &stop, &|_| {}) {
            Ok(Some(a)) => a,
            Ok(None) => continue,
            Err(e) => {
                basis::schrijf(&format!("Hulpje: Pally vragen lukt niet: {}", e));
                continue;
            }
        };
        sinds = Some(nu);
        let gelezen = gesprek::afstand_lees(&antwoord, &mut recent);
        if !gelezen.niet_bevestigd.is_empty() {
            basis::schrijf("Hulpje: opdracht via WhatsApp nog niet bevestigd; Pally vraagt eerst om ja.");
            let _ = crate::pally::Bron::stuur(&crate::pally::Pally, &gesprek::afstand_eerst_bevestigen(&gelezen.niet_bevestigd), &stop, &|_| {});
        }
        for opdracht in gelezen.bevestigd {
            volg_invoer();
            basis::schrijf("Hulpje: opdracht via WhatsApp op het inlogscherm.");
            let (r, gedaan) = g.vraag(&opdracht, Herkomst::OpAfstand);
            let a = r.ok().flatten();
            let _ = crate::pally::Bron::stuur(&crate::pally::Pally, &gesprek::afstand_klaar(&opdracht, a.as_deref(), &gedaan), &stop, &|_| {});
        }
    }
}
