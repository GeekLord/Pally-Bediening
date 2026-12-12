//! Undo queue: remove an entry only after its operation succeeds.

pub fn voer_uit<T>(stappen: &mut Vec<T>, aantal: usize, mut draai_terug: impl FnMut(&T) -> Result<String, String>) -> Result<String, String> {
    let mut uit = vec![];
    for _ in 0..aantal {
        let Some(s) = stappen.last() else {
            if uit.is_empty() {
                return Err("Nothing to undo.".into());
            }
            break;
        };
        match draai_terug(s) {
            Ok(t) => {
                stappen.pop();
                uit.push(t);
            }
            Err(e) => {
                let eerder = if uit.is_empty() { String::new() } else { format!("{}\n", uit.join("\n")) };
                return Err(format!("{}Not undone: {}. The change remains available to retry.", eerder, e));
            }
        }
    }
    Ok(uit.join("\n"))
}

#[cfg(test)]
mod proef {
    use super::*;

    #[test]
    fn mislukte_stap_blijft_voor_nog_een_poging() {
        let mut stappen = vec![1, 2];
        let fout = voer_uit(&mut stappen, 1, |_| Err("file locked".into())).unwrap_err();
        assert!(fout.contains("file locked"));
        assert_eq!(stappen, vec![1, 2]);
        assert_eq!(voer_uit(&mut stappen, 1, |i| Ok(format!("undid {i}"))).unwrap(), "undid 2");
        assert_eq!(stappen, vec![1]);
    }

    #[test]
    fn gedeeltelijk_resultaat_blijft_eerlijk_bij_fout() {
        let mut stappen = vec![1, 2, 3];
        let fout = voer_uit(&mut stappen, 3, |i| if *i == 2 { Err("locked".into()) } else { Ok(format!("undid {i}")) }).unwrap_err();
        assert!(fout.contains("undid 3"));
        assert!(fout.contains("locked"));
        assert_eq!(stappen, vec![1, 2]);
    }

    #[test]
    fn lege_lijst_meldt_geen_actie() {
        let mut stappen: Vec<i32> = vec![];
        assert_eq!(voer_uit(&mut stappen, 1, |_| unreachable!()).unwrap_err(), "Nothing to undo.");
    }
}
