//! Conservative policy for recording keystrokes while teaching.

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum PrivacyStatus {
    Veilig,
    Wachtwoord,
    Onbekend,
}

/// Only the built-in native Edit control can be classified at the instant
/// the key is received. Custom controls remain unknown even if UIA later
/// reports that a different focused element is not a password field.
pub fn native_privacy(klasse: &str, stijl: u32) -> PrivacyStatus {
    if !klasse.eq_ignore_ascii_case("Edit") {
        PrivacyStatus::Onbekend
    } else if stijl & 0x20 != 0 { // ES_PASSWORD
        PrivacyStatus::Wachtwoord
    } else {
        PrivacyStatus::Veilig
    }
}

pub fn bepaal_privacy(native: PrivacyStatus, nu: Result<bool, String>) -> PrivacyStatus {
    match (native, nu) {
        (PrivacyStatus::Wachtwoord, _) | (_, Ok(true)) => PrivacyStatus::Wachtwoord,
        (PrivacyStatus::Veilig, Ok(false)) => PrivacyStatus::Veilig,
        _ => PrivacyStatus::Onbekend,
    }
}


#[cfg(test)]
mod privacy_proef {
    use super::*;

    #[test]
    fn onbekende_en_beschermde_velden_niet_opnemen() {
        assert_eq!(native_privacy("Edit", 0), PrivacyStatus::Veilig);
        assert_eq!(native_privacy("Edit", 0x20), PrivacyStatus::Wachtwoord);
        assert_eq!(native_privacy("Custom", 0), PrivacyStatus::Onbekend);
        assert_eq!(bepaal_privacy(PrivacyStatus::Veilig, Ok(false)), PrivacyStatus::Veilig);
        assert_eq!(bepaal_privacy(PrivacyStatus::Veilig, Ok(true)), PrivacyStatus::Wachtwoord);
        assert_eq!(bepaal_privacy(PrivacyStatus::Veilig, Err("unavailable".into())), PrivacyStatus::Onbekend);
        assert_eq!(bepaal_privacy(PrivacyStatus::Onbekend, Ok(false)), PrivacyStatus::Onbekend);
        assert_eq!(bepaal_privacy(PrivacyStatus::Wachtwoord, Err("unavailable".into())), PrivacyStatus::Wachtwoord);
    }
}
