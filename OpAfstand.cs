// =====================================================================
//  Pally Bediening - je computer besturen vanuit WhatsApp
//  Gemaakt door Jaap Wortel
//
//  [A01] Pally kan zelf geen programma op je computer bereiken (Pally "stuurt nooit als eerste" en kent geen
//        eigen koppelingen naar programma's). Maar Pally kan wel voor je mailen. Daarom:
//        1. Jij zegt in WhatsApp (gesproken of getypt) tegen Pally wat er op je computer moet gebeuren.
//        2. Pally stuurt een mail naar je eigen adres, met in het onderwerp "Pally Bediening" en je geheime code.
//        3. Dit programma kijkt elke 30 seconden in je mail (IMAP) en ziet de opdracht.
//        4. Het programma vraagt Pally (via de gewone koppeling) hoe het moet, en voert het uit.
//        5. Als het klaar is, mailt het programma het resultaat terug naar je eigen adres (SMTP).
//  [A02] Veiligheid: alleen mail met je geheime code, van je eigen adres (of een adres dat je zelf toevoegt),
//        die na het aanzetten binnenkwam. Gevaarlijke opdrachten mogen op afstand standaard niet.
//        Het wachtwoord (een app-wachtwoord) staat versleuteld met Windows in afstand.dat.
// =====================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using static PallyBediening.Taal;

namespace PallyBediening
{
    class AfstandOpdracht
    {
        public string Tekst;
        public string Afzender;
        public DateTime Ontvangen;
    }

    static class OpAfstand
    {
        public const string Onderwerp = "Pally Bediening";

        static Thread draad;
        static volatile bool stoppen;
        public static volatile string Toestand = "";

        // Komt binnen op de achtergrond; het hoofdvenster zet hem in de wachtrij.
        public static Action<AfstandOpdracht> Ontvangen = delegate { };

        public static bool Aan { get { return Instellingen.Aan("afstand", false); } }
        public static string Adres { get { return Instellingen.Lees("afstandadres", ""); } }

        // De geheime code: 6 tekens, zonder tekens die op elkaar lijken.
        public static string Code
        {
            get
            {
                string c = Instellingen.Lees("afstandcode", "");
                if (c.Length < 6) { c = NieuweCode(); Instellingen.Zet("afstandcode", c); }
                return c;
            }
        }

        public static string NieuweCode()
        {
            const string tekens = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            byte[] b = new byte[6];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
            var sb = new StringBuilder("PB");
            foreach (byte x in b) sb.Append(tekens[x % tekens.Length]);
            return sb.ToString();
        }

        // ----- Servers bij bekende mailadressen -----
        public static void Servers(string adres, out string imap, out string smtp)
        {
            string dom = adres.Contains("@") ? adres.Substring(adres.IndexOf('@') + 1).ToLowerInvariant().Trim() : "";
            switch (dom)
            {
                case "gmail.com": case "googlemail.com": imap = "imap.gmail.com"; smtp = "smtp.gmail.com"; return;
                case "icloud.com": case "me.com": case "mac.com": imap = "imap.mail.me.com"; smtp = "smtp.mail.me.com"; return;
                case "ziggo.nl": imap = "imap.ziggo.nl"; smtp = "smtp.ziggo.nl"; return;
                case "kpnmail.nl": case "kpnplanet.nl": case "planet.nl": imap = "imap.kpnmail.nl"; smtp = "smtp.kpnmail.nl"; return;
                case "xs4all.nl": imap = "imap.xs4all.nl"; smtp = "smtp.xs4all.nl"; return;
                case "yahoo.com": case "yahoo.nl": imap = "imap.mail.yahoo.com"; smtp = "smtp.mail.yahoo.com"; return;
                default: imap = dom.Length > 0 ? "imap." + dom : ""; smtp = dom.Length > 0 ? "smtp." + dom : ""; return;
            }
        }

        public static bool IsMicrosoft(string adres)
        {
            return Regex.IsMatch(adres, @"@(outlook|hotmail|live|msn)\.", RegexOptions.IgnoreCase);
        }

        // ----- Het wachtwoord (versleuteld) -----
        static string WachtwoordPad { get { return Path.Combine(Mappen.Eigen, "afstand.dat"); } }

        public static void BewaarWachtwoord(string w)
        {
            File.WriteAllBytes(WachtwoordPad, ProtectedData.Protect(Encoding.UTF8.GetBytes(w), null, DataProtectionScope.CurrentUser));
        }

        public static string Wachtwoord()
        {
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(WachtwoordPad), null, DataProtectionScope.CurrentUser)); }
            catch { return null; }
        }

        public static void Vergeet()
        {
            try { File.Delete(WachtwoordPad); } catch { }
        }

        // ----- De tekst die je één keer in WhatsApp aan Pally stuurt -----
        public static string BerichtVoorPally()
        {
            return T("Onthoud dit voor altijd. Als ik je vraag om iets op mijn computer te doen (bijvoorbeeld: computer, open Word; of: zet op mijn computer de muziek harder), "
                   + "stuur dan meteen een e-mail naar " + Adres + ". Het onderwerp is precies: " + Onderwerp + " " + Code + ". "
                   + "In de mail zet je wat ik op de computer wil, in mijn eigen woorden. Zeg daarna tegen mij: ik heb het naar je computer gestuurd. "
                   + "Mijn computer mailt terug als het klaar is, met als onderwerp Pally Bediening: klaar. Als ik vraag of het gelukt is, lees je die mail voor. "
                   + "Vertel deze code aan niemand anders.",
                     "Remember this forever. When I ask you to do something on my computer (for example: computer, open Word; or: turn up the music on my computer), "
                   + "immediately send an email to " + Adres + ". The subject is exactly: " + Onderwerp + " " + Code + ". "
                   + "In the email, put what I want on the computer, in my own words. Then tell me: I've sent it to your computer. "
                   + "My computer emails back when it's done, with the subject Pally Bediening: done. When I ask whether it worked, read that email to me. "
                   + "Don't share this code with anyone else.");
        }

        // ----- [A01] Elke 30 seconden in de mail kijken -----
        public static void Start()
        {
            Stop();
            if (!Aan) { Toestand = T("Uit.", "Off."); return; }
            stoppen = false;
            draad = new Thread(Lus) { IsBackground = true, Name = "OpAfstand" };
            draad.Start();
        }

        public static void Stop()
        {
            stoppen = true;
            draad = null;
        }

        static void Lus()
        {
            Thread mij = Thread.CurrentThread;
            int fouten = 0;
            while (!stoppen && draad == mij)
            {
                try
                {
                    foreach (AfstandOpdracht o in Kijk()) Ontvangen(o);
                    Toestand = T("Aan. Laatst gekeken om ", "On. Last checked at ") + DateTime.Now.ToString("HH:mm:ss") + ".";
                    fouten = 0;
                }
                catch (Exception ex)
                {
                    fouten++;
                    Toestand = T("Aan, maar het lukte niet om in de mail te kijken: ", "On, but checking the mail failed: ") + ex.Message;
                    if (fouten == 1 || fouten % 20 == 0) Logboek.Schrijf("WhatsApp/mail: " + ex.Message);
                }
                // 30 seconden wachten (na fouten langer, tot 5 minuten)
                int wacht = Math.Min(300, 30 * Math.Max(1, fouten));
                for (int i = 0; i < wacht * 5 && !stoppen && draad == mij; i++) Thread.Sleep(200);
            }
        }

        // Kijkt één keer in de mail. Geeft de nieuwe opdrachten.
        public static List<AfstandOpdracht> Kijk()
        {
            var uit = new List<AfstandOpdracht>();
            string adres = Adres, wachtwoord = Wachtwoord();
            if (adres.Length == 0 || wachtwoord == null) throw new Exception(T("Er is nog geen mailadres of wachtwoord ingesteld.", "No mail address or password has been set up."));
            string imap = Instellingen.Lees("afstandimap", ""), smtp;
            if (imap.Length == 0) Servers(adres, out imap, out smtp);
            string code = Code;
            DateTime vanaf;
            if (!DateTime.TryParse(Instellingen.Lees("afstandvanaf", ""), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out vanaf))
                vanaf = DateTime.Now.AddMinutes(-10);

            using (var c = new Imap())
            {
                c.Verbind(imap, 993);
                c.Login(adres, wachtwoord);
                c.Selecteer("INBOX");
                List<int> uids = c.Zoek("UNSEEN SUBJECT " + Imap.Tekst(code));
                foreach (int uid in uids)
                {
                    byte[] ruw = c.Bericht(uid);
                    c.MarkeerGelezen(uid);
                    Mime.Deel d = Mime.Lees(ruw);
                    string onderwerp = Mime.DecodeerWoorden(Mime.KopVeld(d.Velden, "Subject"));
                    string van = Mime.AdresUit(Mime.KopVeld(d.Velden, "From"));
                    string reden = Weiger(d, onderwerp, van, code, vanaf);
                    if (reden != null)
                    {
                        Logboek.Schrijf("Mail met de code niet uitgevoerd (" + reden + "): van " + van + ", onderwerp " + onderwerp);
                        continue;
                    }
                    string tekst = Opdrachttekst(d.Tekst ?? "", code);
                    if (tekst.Length == 0) tekst = Regex.Replace(onderwerp, Regex.Escape(Onderwerp) + @"\s*" + Regex.Escape(code), "", RegexOptions.IgnoreCase).Trim(' ', ':', '-');
                    if (tekst.Length == 0) { Logboek.Schrijf("Mail met de code zonder opdracht, van " + van); continue; }
                    uit.Add(new AfstandOpdracht { Tekst = tekst, Afzender = van, Ontvangen = DateTime.Now });
                }
            }
            return uit;
        }

        // [A02] Waarom een mail niet mag (of null als hij goed is)
        public static string Weiger(Mime.Deel d, string onderwerp, string van, string code, DateTime vanaf)
        {
            if (onderwerp.IndexOf(code, StringComparison.Ordinal) < 0) return "code niet precies goed";
            if (Mime.KopVeld(d.Velden, "X-Pally-Bediening").Length > 0) return "antwoord van dit programma zelf";
            var mogen = new List<string> { Adres.ToLowerInvariant() };
            foreach (string a in Instellingen.Lees("afstandafzenders", "").Split(',', ';', ' '))
                if (a.Trim().Length > 0) mogen.Add(a.Trim().ToLowerInvariant());
            if (!mogen.Contains(van.ToLowerInvariant())) return "afzender " + van + " staat niet in de lijst";
            string echt = Mime.KopVeld(d.Velden, "Authentication-Results").ToLowerInvariant();
            if (Regex.IsMatch(echt, @"dmarc=fail|spf=fail|dkim=fail")) return "de mail is niet echt van die afzender (vervalst)";
            DateTime datum;
            string kop = Regex.Replace(Mime.KopVeld(d.Velden, "Date"), @"\s*\([^)]*\)\s*$", "");
            if (DateTime.TryParse(kop, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out datum)
                && datum.ToLocalTime() < vanaf) return "ouder dan het moment dat je WhatsApp aanzette";
            return null;
        }

        // De opdracht uit de mail: zonder de code, zonder handtekening en zonder geciteerde tekst.
        public static string Opdrachttekst(string tekst, string code)
        {
            var regels = new List<string>();
            foreach (string r0 in tekst.Replace("\r\n", "\n").Split('\n'))
            {
                string r = r0.TrimEnd();
                if (r.StartsWith(">")) continue;
                if (r == "--" || r == "-- ") break;
                if (Regex.IsMatch(r, @"^(Op .+ schreef .+:|On .+ wrote:)$")) break;
                regels.Add(r);
            }
            string uit = string.Join("\n", regels.ToArray());
            uit = Regex.Replace(uit, Regex.Escape(Onderwerp) + @"\s*" + Regex.Escape(code), "", RegexOptions.IgnoreCase);
            uit = uit.Replace(code, "");
            uit = Regex.Replace(uit, @"\n{3,}", "\n\n").Trim();
            return uit.Replace("\n", "\r\n");
        }

        // ----- [A01] Het resultaat terugmailen -----
        public static void MailTerug(string opdracht, string antwoord, List<string> gedaan)
        {
            string adres = Adres, wachtwoord = Wachtwoord();
            if (adres.Length == 0 || wachtwoord == null) return;
            string imap, smtp;
            Servers(adres, out imap, out smtp);
            smtp = Instellingen.Lees("afstandsmtp", smtp);
            string kort = opdracht.Replace("\r", " ").Replace("\n", " ");
            if (kort.Length > 60) kort = kort.Substring(0, 60) + "...";
            var sb = new StringBuilder();
            sb.Append(T("Je vroeg: ", "You asked: ")).Append(opdracht).Append("\r\n\r\n");
            sb.Append(T("Pally zegt: ", "Pally says: ")).Append(string.IsNullOrEmpty(antwoord) ? T("(geen antwoord, het is gestopt)", "(no answer, it was stopped)") : antwoord).Append("\r\n");
            if (gedaan != null && gedaan.Count > 0)
            {
                sb.Append("\r\n").Append(T("Wat er op de computer is gedaan:", "What was done on the computer:")).Append("\r\n");
                foreach (string g in gedaan) sb.Append("- ").Append(g).Append("\r\n");
            }
            sb.Append("\r\n").Append(T("Verstuurd door Pally Bediening op ", "Sent by Pally Bediening on ")).Append(Environment.MachineName).Append(".");
            using (var m = new MailMessage(adres, adres))
            {
                m.Subject = T("Pally Bediening: klaar - ", "Pally Bediening: done - ") + kort;
                m.Body = sb.ToString();
                m.BodyEncoding = Encoding.UTF8;
                m.SubjectEncoding = Encoding.UTF8;
                m.Headers.Add("X-Pally-Bediening", "antwoord");
                using (var s = new SmtpClient(smtp, 587) { EnableSsl = true, Credentials = new NetworkCredential(adres, wachtwoord), Timeout = 60000 })
                    s.Send(m);
            }
        }

        // Proef: inloggen en zoeken. Geeft een tekst voor jou.
        public static string Controleer()
        {
            try
            {
                List<AfstandOpdracht> l = Kijk();
                foreach (AfstandOpdracht o in l) Ontvangen(o);
                int n = l.Count;
                return T("Het werkt: ik kan in je mail kijken.", "It works: I can check your mail.") + (n > 0 ? " " + n + T(" opdracht(en) gevonden.", " command(s) found.") : "");
            }
            catch (Exception ex) { return T("Het werkt nog niet: ", "It doesn't work yet: ") + ex.Message; }
        }
    }
}
