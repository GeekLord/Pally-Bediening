// =====================================================================
//  Pally Bediening - je computer besturen vanuit WhatsApp
//  Gemaakt door Jaap Wortel
//
//  [A01] Pally kan zelf geen programma op je computer bereiken: Pally stuurt nooit als eerste een bericht,
//        en je kunt in Pally geen eigen programma koppelen. Het kan alleen andersom. Daarom (Jaaps keuze, 7 dec 2026,
//        zonder mail): het programma vraagt Pally regelmatig (standaard elke minuut) via de koppeling of je in
//        WhatsApp iets voor je computer hebt gevraagd.
//        1. Jij zegt in WhatsApp (gesproken of getypt): "computer, open Word".
//        2. Pally onthoudt dat (dat leer je Pally één keer met het bericht uit het menu WhatsApp).
//        3. Bij de volgende vraag van dit programma geeft Pally de opdracht: <task>open Word</task>
//        4. Het programma voert hem uit, samen met Pally, en vertelt Pally daarna hoe het ging.
//  [A02] Alleen als het programma niets anders doet, wordt er bij Pally gekeken (op dezelfde draad als het gesprek).
//        Wat op afstand mag, staat in Instellingen, Wat mag via WhatsApp (standaard: niet de gevaarlijke dingen).
//  Niet getest met de echte Pally (7 dec 2026): of Pally in de koppeling ziet wat je in WhatsApp zei, moet Jaap proberen.
// =====================================================================

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using static PallyBediening.Taal;

namespace PallyBediening
{
    static class OpAfstand
    {
        public static bool Aan { get { return Instellingen.Aan("afstand", false); } }

        // Hoe vaak kijken, in seconden (30 tot 600)
        public static int Interval { get { return Math.Max(30, Math.Min(600, Instellingen.Getal("afstandinterval", 60))); } }

        public static DateTime LaatstGekeken = DateTime.MinValue;
        public static string Toestand = "";
        static readonly List<string> recent = new List<string>();

        public static bool Tijd { get { return Aan && Pally.Gekoppeld && (DateTime.Now - LaatstGekeken).TotalSeconds >= Interval; } }

        // ----- Wat het programma aan Pally vraagt -----
        public static string Vraag()
        {
            string sinds = LaatstGekeken == DateTime.MinValue ? "the last 15 minutes" : LaatstGekeken.ToString("HH:mm:ss") + " (computer time, now " + DateTime.Now.ToString("HH:mm:ss") + ")";
            return "[Pally Bediening check-in] This is the program Pally Bediening on the user's Windows computer, asking automatically. "
                 + "Has the user, in WhatsApp or another chat with you, asked you to do something on their computer since " + sinds + ", that you have not given to me yet? "
                 + "If yes, reply with each request in its own block, in the user's own words: <task>open Word and start a letter to Marie</task> "
                 + "If there is nothing new, reply with exactly: NONE. "
                 + "Do not send the user a message about this check. Only give a request once.";
        }

        // ----- De opdrachten uit het antwoord van Pally -----
        static readonly Regex Taak = new Regex(@"<task>(.*?)</task>", RegexOptions.Singleline | RegexOptions.IgnoreCase);

        public static List<string> Lees(string antwoord)
        {
            var uit = new List<string>();
            if (string.IsNullOrEmpty(antwoord)) return uit;
            if (antwoord.IndexOf("&lt;task", StringComparison.OrdinalIgnoreCase) >= 0) antwoord = System.Net.WebUtility.HtmlDecode(antwoord);
            foreach (Match m in Taak.Matches(antwoord))
            {
                string t = m.Groups[1].Value.Trim();
                if (t.Length == 0 || t.Equals("NONE", StringComparison.OrdinalIgnoreCase)) continue;
                // Niet twee keer hetzelfde binnen een kwartier (Pally kan iets dubbel geven)
                string sleutel = Regex.Replace(t.ToLowerInvariant(), @"\W+", " ").Trim();
                lock (recent)
                {
                    if (recent.Contains(sleutel)) continue;
                    recent.Add(sleutel);
                    if (recent.Count > 50) recent.RemoveAt(0);
                }
                uit.Add(t);
            }
            return uit;
        }

        // Een kwartier na een opdracht mag dezelfde tekst weer (bijvoorbeeld "geluid harder").
        public static void VergeetOud()
        {
            lock (recent) if ((DateTime.Now - LaatstGekeken).TotalMinutes > 15) recent.Clear();
        }

        // ----- Na het uitvoeren: Pally vertellen hoe het ging -----
        public static string Klaar(string opdracht, string antwoord, List<string> gedaan)
        {
            var sb = new StringBuilder();
            sb.Append("[Pally Bediening] The request from WhatsApp \"").Append(opdracht).Append("\" is finished on the computer.\r\n");
            sb.Append("Result: ").Append(string.IsNullOrEmpty(antwoord) ? "(stopped before the end)" : antwoord).Append("\r\n");
            if (gedaan != null && gedaan.Count > 0)
            {
                sb.Append("Done on the computer:\r\n");
                foreach (string g in gedaan) sb.Append("- ").Append(g).Append("\r\n");
            }
            sb.Append("If you can, tell the user this result in WhatsApp, in ").Append(Engels ? "English" : "Dutch").Append(". Reply to me with just OK.");
            return sb.ToString();
        }

        // ----- De tekst die je één keer in WhatsApp aan Pally stuurt -----
        public static string BerichtVoorPally()
        {
            return T("Onthoud dit voor altijd. Op mijn computer draait het programma Pally Bediening. Dat vraagt je elke minuut of ik iets op mijn computer wil. "
                   + "Als ik in WhatsApp zeg dat je iets op mijn computer moet doen (bijvoorbeeld: computer, open Word; of: zet op mijn computer de muziek harder), "
                   + "onthoud dat dan als opdracht voor mijn computer en zeg: ik geef het door aan je computer. "
                   + "Als Pally Bediening je vraagt of er opdrachten zijn, geef je die opdracht dan precies één keer, in mijn eigen woorden. "
                   + "Als Pally Bediening zegt dat het klaar is, vertel mij dan hoe het ging.",
                     "Remember this forever. My computer runs the program Pally Bediening. It asks you every minute whether I want something on my computer. "
                   + "When I tell you in WhatsApp to do something on my computer (for example: computer, open Word; or: turn up the music on my computer), "
                   + "remember it as a request for my computer and say: I'll pass it on to your computer. "
                   + "When Pally Bediening asks you for requests, give that request exactly once, in my own words. "
                   + "When Pally Bediening says it is finished, tell me how it went.");
        }
    }
}
