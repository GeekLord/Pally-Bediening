// =====================================================================
//  Pally Bediening - het gesprek met Pally
//  Gemaakt door Jaap Wortel
//
//  [G01] Pally kan zelf niet bij de computer: Pally kan alleen tekst terugsturen. Daarom:
//        1. Het programma stuurt je vraag naar Pally, met uitleg over alle opdrachten (Engels, dat begrijpt Pally het best).
//        2. Pally antwoordt met opdrachten in blokjes: <computer>{"action": "open_program", "name": "Word"}</computer>
//        3. Het programma voert ze uit (en vraagt jou eerst toestemming, als dat zo is ingesteld) en stuurt de
//           resultaten terug naar Pally.
//        4. Dat herhaalt zich tot Pally antwoordt zonder blokje: dat is het antwoord voor jou.
//  [G02] Toestemming: hier aan de computer (instelling "toestemming") en op afstand via WhatsApp ("afstandtoestemming").
//  [G03] Alles wat Pally doet, komt in het logboek.
// =====================================================================

using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using static PallyBediening.Taal;

namespace PallyBediening
{
    enum Bron { Hier, OpAfstand }

    enum Keuze { Ja, JaVoorAlles, Nee, Stop }

    class Opdracht
    {
        public string Json;
        public Actie Actie;          // null als Pally een onbekende opdracht gaf
        public Gegevens Gegevens;
        public string Fout;          // als de opdracht niet te lezen was
    }

    class PallyReactie
    {
        public string Tekst = "";    // de tekst buiten de blokjes: voor jou
        public List<Opdracht> Opdrachten = new List<Opdracht>();
    }

    class Gesprek
    {
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        readonly IPally pally;
        public volatile bool Stoppen;
        // Wat er bij de laatste vraag op de computer is gedaan (voor de mail terug)
        public List<string> Gedaan = new List<string>();

        // Laat iets zien in het gesprek: wie ("Jij", "Pally", "Computer") en de tekst.
        public Action<string, string> Toon = delegate { };
        // Een korte melding voor de schermlezer ("Pally is bezig").
        public Action<string> Melding = delegate { };
        // Vraag jou om toestemming. Wordt op de achtergrond aangeroepen; het venster zorgt voor de UI-draad.
        public Func<Actie, Gegevens, Keuze> VraagToestemming = delegate { return Keuze.Nee; };

        public Gesprek(IPally pally) { this.pally = pally; }

        // ----- [G01] De uitleg voor Pally -----
        public static string Uitleg(Bron bron)
        {
            var sb = new StringBuilder();
            sb.Append("[Pally Bediening] This message comes from \"Pally Bediening\", a program on the user's Windows computer that lets you control that computer. ");
            sb.Append("The user is blind and uses a screen reader (JAWS or NVDA). Help the user by operating the computer for them.\r\n\r\n");
            sb.Append("HOW: put commands in your reply, each one like this:\r\n<computer>{\"action\": \"open_program\", \"name\": \"Word\"}</computer>\r\n");
            sb.Append("The program executes them in order and sends you the results in the next message. Then give the next commands. ");
            sb.Append("When the task is done (or you need to ask the user something), reply WITHOUT any <computer> block: that text is read aloud to the user.\r\n\r\n");
            sb.Append("RULES:\r\n");
            sb.Append("- Work step by step. After starting or opening something, use wait and then read_window to see what happened, before typing or clicking.\r\n");
            sb.Append("- Use the numbers from read_window with click and set_field. Keyboard shortcuts with press_keys are fine too.\r\n");
            sb.Append("- Do not buy anything, send messages or emails, or delete things unless the user clearly asked for it. Never type passwords the user did not give you.\r\n");
            sb.Append("- Some commands need the user's permission. If the result says it was refused, do not try the same thing again another way; tell the user.\r\n");
            sb.Append("- Keep the text for the user short and plain. Answer the user in " + (Engels ? "English" : "Dutch (simple language, use \"je\")") + ".\r\n");
            if (bron == Bron.OpAfstand)
            {
                sb.Append("- This request came from the user through WhatsApp; the user is probably NOT at the computer. Nobody can answer questions on the computer screen. ");
                sb.Append(Instellingen.Lees("afstandtoestemming", "wijzigingen") == "alles"
                    ? "All commands are allowed.\r\n"
                    : Instellingen.Lees("afstandtoestemming", "wijzigingen") == "lezen"
                        ? "Only commands that look (no changes) are allowed from a distance.\r\n"
                        : "Commands run_command and power are not allowed from a distance.\r\n");
                sb.Append("- Your final answer will be emailed to the user; if you can, also tell the user the result in WhatsApp.\r\n");
            }
            sb.Append("\r\nKNOWN FOLDERS:\r\n").Append(Computer.BekendeMappen()).Append("\r\n");
            sb.Append("Windows: ").Append(Computer.WindowsNaam()).Append(", language of the user: ").Append(Engels ? "English" : "Dutch").Append("\r\n\r\n");
            sb.Append("COMMANDS (action and data):\r\n");
            foreach (Actie a in Computer.Alle) sb.Append("- ").Append(a.Naam).Append(": ").Append(a.Uitleg).Append("\r\n");
            return sb.ToString();
        }

        // ----- [G01] Het antwoord van Pally lezen -----
        static readonly Regex Blok = new Regex(@"<computer>(.*?)</computer>", RegexOptions.Singleline | RegexOptions.IgnoreCase);

        public static PallyReactie Lees(string antwoord)
        {
            var r = new PallyReactie();
            antwoord = antwoord ?? "";
            if (antwoord.IndexOf("&lt;computer", StringComparison.OrdinalIgnoreCase) >= 0) antwoord = WebUtility.HtmlDecode(antwoord);
            foreach (Match m in Blok.Matches(antwoord))
            {
                var o = new Opdracht { Json = m.Groups[1].Value.Trim() };
                string json = Regex.Replace(o.Json, @"^```(?:json)?\s*|\s*```$", "").Trim();
                try
                {
                    var d = Json.DeserializeObject(json) as Dictionary<string, object>;
                    if (d == null) throw new Exception("not a JSON object");
                    string naam = null;
                    object n;
                    if (d.TryGetValue("action", out n) || d.TryGetValue("actie", out n) || d.TryGetValue("command", out n)) naam = Convert.ToString(n);
                    if (string.IsNullOrEmpty(naam)) o.Fout = "No \"action\" in this command.";
                    else
                    {
                        o.Actie = Computer.Zoek(naam);
                        if (o.Actie == null) o.Fout = "Unknown action \"" + naam + "\".";
                    }
                    o.Gegevens = new Gegevens(d);
                }
                catch (Exception ex) { o.Fout = "Could not read this command (" + ex.Message + "). Use valid JSON."; }
                r.Opdrachten.Add(o);
            }
            string tekst = Blok.Replace(antwoord, "");
            tekst = Regex.Replace(tekst, @"[ \t]+\r?\n", "\r\n");
            tekst = Regex.Replace(tekst, @"(\r?\n){3,}", "\r\n\r\n").Trim();
            r.Tekst = tekst;
            return r;
        }

        // ----- [G02] Toestemming -----
        // Moet het programma jou eerst vragen? (alleen bij Bron.Hier)
        public static bool MoetVragen(Risico r)
        {
            switch (Instellingen.Lees("toestemming", "wijzigingen"))
            {
                case "altijd": return true;
                case "gevaarlijk": return r == Risico.Gevaarlijk;
                case "nooit": return false;
                default: return r != Risico.Lezen;
            }
        }

        // Mag dit op afstand (via WhatsApp)?
        public static bool MagOpAfstand(Risico r)
        {
            switch (Instellingen.Lees("afstandtoestemming", "wijzigingen"))
            {
                case "alles": return true;
                case "lezen": return r == Risico.Lezen;
                default: return r != Risico.Gevaarlijk;
            }
        }

        // ----- Een vraag van jou, helemaal afhandelen. Geeft het laatste antwoord van Pally (of null bij stoppen). -----
        public string Vraag(string vraag, Bron bron)
        {
            Stoppen = false;
            bool jaVoorAlles = false;
            int maxRondes = Math.Max(1, Math.Min(100, Instellingen.Getal("maxrondes", 25)));
            Logboek.Schrijf((bron == Bron.OpAfstand ? "Vraag via WhatsApp: " : "Vraag: ") + vraag);

            string bericht = Instellingen.Aan("besturen", true)
                ? Uitleg(bron) + "\r\nTHE USER'S REQUEST:\r\n" + vraag
                : vraag;
            string laatste = null;
            var gedaan = new List<string>();
            Gedaan = gedaan;

            for (int ronde = 1; ; ronde++)
            {
                Melding(ronde == 1 ? T("Ik vraag het aan Pally.", "I'm asking Pally.") : T("Pally denkt na.", "Pally is thinking."));
                string antwoord = pally.Stuur(bericht, () => Stoppen, t => Melding(t));
                if (Stoppen || antwoord == null) { Logboek.Schrijf("Gestopt."); return null; }

                PallyReactie r = Instellingen.Aan("besturen", true) ? Lees(antwoord) : new PallyReactie { Tekst = antwoord };
                if (r.Tekst.Length > 0) { Toon("Pally", r.Tekst); laatste = r.Tekst; }
                if (r.Opdrachten.Count == 0)
                {
                    if (r.Tekst.Length == 0) { laatste = T("Pally gaf een leeg antwoord.", "Pally gave an empty answer."); Toon("Pally", laatste); }
                    Logboek.Schrijf("Pally: " + laatste);
                    return laatste;
                }

                // De opdrachten uitvoeren
                var resultaten = new StringBuilder("[Pally Bediening] Results:\r\n");
                int nr = 0;
                bool gestopt = false;
                foreach (Opdracht o in r.Opdrachten)
                {
                    nr++;
                    string uitkomst;
                    if (gestopt) uitkomst = "Not done (the user stopped).";
                    else if (o.Fout != null) uitkomst = "ERROR: " + o.Fout;
                    else
                    {
                        string wat = o.Actie.Beschrijf(o.Gegevens);
                        bool mag = true;
                        if (bron == Bron.OpAfstand)
                        {
                            if (!MagOpAfstand(o.Actie.Risico)) { mag = false; uitkomst = "REFUSED: this command is not allowed from a distance (setting on the computer)."; Toon("Computer", T("Niet gedaan (niet toegestaan op afstand): ", "Not done (not allowed from a distance): ") + wat); }
                            else uitkomst = null;
                        }
                        else if (MoetVragen(o.Actie.Risico) && !(jaVoorAlles && o.Actie.Risico != Risico.Gevaarlijk))
                        {
                            Keuze k = VraagToestemming(o.Actie, o.Gegevens);
                            if (k == Keuze.JaVoorAlles) jaVoorAlles = true;
                            if (k == Keuze.Stop) { Stoppen = true; gestopt = true; mag = false; uitkomst = "Not done (the user stopped)."; }
                            else if (k == Keuze.Nee) { mag = false; uitkomst = "REFUSED by the user."; Toon("Computer", T("Niet gedaan (jij zei nee): ", "Not done (you said no): ") + wat); }
                            else uitkomst = null;
                        }
                        else uitkomst = null;

                        if (mag && !Stoppen)
                        {
                            Toon("Computer", wat);
                            try { uitkomst = "OK: " + o.Actie.Doe(o.Gegevens); }
                            catch (OpdrachtFout ex) { uitkomst = "ERROR: " + ex.Message; }
                            catch (Exception ex) { uitkomst = "ERROR: " + ex.Message; Logboek.Fout(o.Actie.Naam, ex); }
                            gedaan.Add(wat);
                            Logboek.Schrijf("Gedaan: " + wat + "\r\n" + (uitkomst.Length > 300 ? uitkomst.Substring(0, 300) + "..." : uitkomst));
                        }
                        else if (Stoppen && uitkomst == null) uitkomst = "Not done (the user stopped).";
                        if (uitkomst.StartsWith("REFUSED")) Logboek.Schrijf("Niet gedaan: " + wat + " (" + uitkomst + ")");
                    }
                    resultaten.Append(nr).Append(". ").Append(o.Json.Length > 200 ? o.Json.Substring(0, 200) + "..." : o.Json).Append("\r\n   ").Append(uitkomst).Append("\r\n");
                }
                if (Stoppen) { Logboek.Schrijf("Gestopt door de gebruiker."); return null; }

                if (ronde >= maxRondes)
                {
                    resultaten.Append("\r\nThe step limit (" + maxRondes + " rounds) is reached. Do not give more commands. Tell the user briefly what was done and what is left.");
                    bericht = resultaten.ToString();
                    string slot = pally.Stuur(bericht, () => Stoppen, t => Melding(t));
                    if (slot == null) return null;
                    laatste = Lees(slot).Tekst;
                    if (laatste.Length == 0) laatste = T("Pally is gestopt na ", "Pally stopped after ") + maxRondes + T(" stappen.", " steps.");
                    Toon("Pally", laatste);
                    Logboek.Schrijf("Pally (na de grens): " + laatste);
                    return laatste;
                }
                resultaten.Append("\r\nGive the next <computer> commands, or answer the user without a block when the task is done.");
                bericht = resultaten.ToString();
            }
        }
    }
}
