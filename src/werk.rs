//! Cancellation for the worker queue and the sign-in helper. A stop signal is
//! captured when work is submitted, not when the worker gets around to it.

use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};

pub struct Werk(Mutex<Option<Arc<AtomicBool>>>);

impl Werk {
    pub const fn nieuw() -> Self {
        Self(Mutex::new(None))
    }

    /// Repeated role notifications from the service must not replace a live signal.
    pub fn start(&self) {
        self.0.lock().unwrap().get_or_insert_with(Arc::default);
    }

    pub fn sein(&self) -> Option<Arc<AtomicBool>> {
        self.0.lock().unwrap().clone()
    }

    /// Cancel running and queued work. Only future submissions get a fresh signal.
    pub fn onderbreek(&self) {
        if let Some(sein) = self.0.lock().unwrap().as_mut() {
            sein.store(true, Ordering::SeqCst);
            *sein = Arc::default();
        }
    }

    /// As above, but also refuse new work until explicitly started again.
    pub fn pauzeer(&self) {
        if let Some(sein) = self.0.lock().unwrap().take() {
            sein.store(true, Ordering::SeqCst);
        }
    }
}

/// Service-side handoff. A broken connection or Windows sign-out is not an
/// explicit Exit. A pause must survive even a restart of the service itself.
pub struct Overdracht {
    verbonden: u32,
    pauze: PathBuf,
}

impl Overdracht {
    pub fn nieuw(map: PathBuf) -> Self {
        Self {
            verbonden: 0,
            pauze: map.join("afgesloten"),
        }
    }

    pub fn verbinden(&mut self) -> std::io::Result<()> {
        self.verbonden += 1;
        match std::fs::remove_file(&self.pauze) {
            Err(e) if e.kind() == std::io::ErrorKind::NotFound => Ok(()),
            r => r,
        }
    }

    pub fn verbreken(&mut self) {
        self.verbonden -= 1;
    }

    pub fn afsluiten(&self) -> std::io::Result<()> {
        std::fs::write(&self.pauze, [])
    }

    pub fn mag_overnemen(&self) -> bool {
        self.verbonden == 0 && matches!(self.pauze.try_exists(), Ok(false))
    }
}

#[cfg(test)]
mod proef {
    use super::*;
    use std::sync::mpsc;

    #[test]
    fn noodstop_annuleert_ook_de_wachtrij() {
        let werk = Werk::nieuw();
        werk.start();
        let bezig = werk.sein().unwrap();
        let (tx, rx) = mpsc::channel();
        tx.send(werk.sein().unwrap()).unwrap();
        werk.onderbreek();
        tx.send(werk.sein().unwrap()).unwrap();
        assert!(bezig.load(Ordering::SeqCst));
        assert!(rx.recv().unwrap().load(Ordering::SeqCst));
        assert!(!rx.recv().unwrap().load(Ordering::SeqCst));
    }

    #[test]
    fn wachten_stopt_ook_een_lopende_controle() {
        let werk = Werk::nieuw();
        assert!(werk.sein().is_none());
        werk.start();
        let controle = werk.sein().unwrap();
        werk.start();
        werk.pauzeer();
        werk.onderbreek();
        assert!(werk.sein().is_none());
        werk.start();
        assert!(controle.load(Ordering::SeqCst));
        assert!(!werk.sein().unwrap().load(Ordering::SeqCst));
    }

    #[test]
    fn afsluiten_is_geen_windows_afmelding() {
        let map = std::env::temp_dir().join(format!("pally-overdracht-{}", std::process::id()));
        std::fs::create_dir_all(&map).unwrap();
        let mut rol = Overdracht::nieuw(map.clone());
        rol.verbinden().unwrap();
        assert!(!rol.mag_overnemen()); // still running, including when hidden or locked
        rol.verbreken();
        assert!(rol.mag_overnemen()); // signed out normally
        rol.verbinden().unwrap();
        rol.afsluiten().unwrap();
        rol.verbreken();
        assert!(!rol.mag_overnemen());
        let mut herstart = Overdracht::nieuw(map.clone());
        assert!(!herstart.mag_overnemen());
        herstart.verbinden().unwrap();
        assert!(!herstart.mag_overnemen());
        herstart.verbreken();
        assert!(herstart.mag_overnemen());
        std::fs::remove_dir(map).unwrap();
    }
}
