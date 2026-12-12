//! One permission policy for local questions, unattended work and MCP tools.

#[derive(Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Debug)]
pub enum Risico {
    Lezen,
    Wijzigen,
    Gevaarlijk,
    /// Requires a separate Yes on this computer. No unattended or blanket approval.
    AltijdVragen,
}

impl Risico {
    pub fn apart_bevestigen(self) -> bool {
        matches!(self, Self::Gevaarlijk | Self::AltijdVragen)
    }

    pub fn vraag_hier(self, instelling: &str, ja_voor_alles: bool) -> bool {
        if self == Self::AltijdVragen {
            return true;
        }
        if ja_voor_alles && !self.apart_bevestigen() {
            return false;
        }
        match instelling {
            "altijd" => true,
            "gevaarlijk" => self == Self::Gevaarlijk,
            "nooit" => false,
            _ => self != Self::Lezen,
        }
    }

    pub fn vraag_mcp(self, instelling: bool) -> bool {
        self == Self::AltijdVragen || (instelling && self != Self::Lezen)
    }

    pub fn mag_op_afstand(self, instelling: &str, naam: &str) -> bool {
        if self == Self::AltijdVragen {
            return false;
        }
        match instelling {
            "alles" => true,
            "lezen" => self == Self::Lezen,
            "veilig" | "safe" => self == Self::Lezen || VEILIG_AFSTAND.contains(&naam),
            _ => !self.apart_bevestigen(),
        }
    }
}

// Canonical action names from the registry, not user-supplied strings.
const VEILIG_AFSTAND: &[&str] = &[
    "open_program",
    "open_file",
    "open_website",
    "focus_window",
    "show_in_explorer",
    "say",
    "media",
    "volume",
];

#[cfg(test)]
mod proef {
    use super::Risico::*;

    #[test]
    fn altijd_vragen_ook_bij_ruime_toestemming() {
        for keuze in ["altijd", "wijzigingen", "gevaarlijk", "nooit", "onbekend"] {
            assert!(AltijdVragen.vraag_hier(keuze, false));
            assert!(AltijdVragen.vraag_hier(keuze, true));
        }
        for keuze in ["lezen", "veilig", "safe", "wijzigingen", "alles", "onbekend"] {
            assert!(!AltijdVragen.mag_op_afstand(keuze, "delete"));
        }
        assert!(AltijdVragen.vraag_mcp(true));
        assert!(AltijdVragen.vraag_mcp(false));
        assert!(AltijdVragen.apart_bevestigen());
    }

    #[test]
    fn andere_acties_houden_hun_instellingen() {
        assert!(Wijzigen.vraag_hier("wijzigingen", false));
        assert!(!Wijzigen.vraag_hier("wijzigingen", true));
        assert!(Gevaarlijk.vraag_hier("wijzigingen", true));
        assert!(!Wijzigen.vraag_mcp(false));
        assert!(!Lezen.vraag_mcp(true));
        assert!(Lezen.mag_op_afstand("lezen", "wait"));
        assert!(Wijzigen.mag_op_afstand("veilig", "open_program"));
        assert!(!Wijzigen.mag_op_afstand("safe", "type_text"));
        assert!(Wijzigen.mag_op_afstand("wijzigingen", "type_text"));
        assert!(!Gevaarlijk.mag_op_afstand("wijzigingen", "power"));
    }
}
