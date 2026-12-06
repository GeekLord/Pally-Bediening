// =====================================================================
//  Pally Bediening - een kleine IMAP-client en MIME-lezer
//  Overgenomen uit Computerhulp Maatje (Mail.cs, 0.0.0.15). Gebruikt door OpAfstand.cs:
//  zo komen opdrachten uit WhatsApp (via Pally en je mail) bij dit programma.
// =====================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using static PallyBediening.Taal;

namespace PallyBediening
{
    class MailBijlage
    {
        public string Naam = "";
        public long Grootte;
        public byte[] Inhoud;
    }

    // =================================================================
    //  Een kleine IMAP-client (alleen wat Maatje nodig heeft)
    // =================================================================
    class Imap : IDisposable
    {
        public class Kop { public int Uid; public bool Gelezen; public DateTime Datum; public List<KeyValuePair<string, string>> Velden; }

        TcpClient tcp;
        Stream stroom;
        int volgnummer;

        public void Verbind(string host, int poort)
        {
            if (string.IsNullOrEmpty(host)) throw new InvalidOperationException("Geen mailserver ingesteld.");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            tcp = new TcpClient();
            tcp.ReceiveTimeout = 60000; tcp.SendTimeout = 60000;
            tcp.Connect(host, poort);
            SslStream ssl = new SslStream(tcp.GetStream(), false);
            ssl.AuthenticateAsClient(host);
            stroom = ssl;
            string groet = LeesRegel();
            if (!groet.StartsWith("* OK") && !groet.StartsWith("* PREAUTH")) throw new IOException("De mailserver begroet niet goed: " + groet);
        }

        public void Dispose()
        {
            try { if (stroom != null) Opdracht("LOGOUT"); } catch { }
            try { if (stroom != null) stroom.Dispose(); } catch { }
            try { if (tcp != null) tcp.Close(); } catch { }
        }

        // ----- Lezen en schrijven -----
        readonly byte[] buffer = new byte[65536];
        int bufferVan, bufferTot;

        int LeesByte()
        {
            if (bufferVan >= bufferTot)
            {
                bufferTot = stroom.Read(buffer, 0, buffer.Length);
                bufferVan = 0;
                if (bufferTot <= 0) throw new IOException("De verbinding met de mailserver is weggevallen.");
            }
            return buffer[bufferVan++];
        }

        string LeesRegel()
        {
            MemoryStream ms = new MemoryStream();
            while (true)
            {
                int b = LeesByte();
                if (b == '\n') break;
                if (b != '\r') ms.WriteByte((byte)b);
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        byte[] LeesBytes(int n)
        {
            byte[] uit = new byte[n];
            for (int i = 0; i < n; i++) uit[i] = (byte)LeesByte();
            return uit;
        }

        void Schrijf(string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s);
            stroom.Write(b, 0, b.Length);
            stroom.Flush();
        }

        // Een regel van het antwoord, met de letterlijke stukken ({n} gevolgd door n bytes) erbij
        public class Regel { public string Tekst = ""; public List<byte[]> Letterlijk = new List<byte[]>(); }

        Regel LeesAntwoordregel()
        {
            Regel r = new Regel();
            string deel = LeesRegel();
            while (true)
            {
                Match m = Regex.Match(deel, @"\{(\d+)\}$");
                r.Tekst += deel;
                if (!m.Success) break;
                r.Letterlijk.Add(LeesBytes(int.Parse(m.Groups[1].Value)));
                r.Tekst += "\0";   // hier stond het letterlijke stuk
                deel = LeesRegel();
            }
            return r;
        }

        // Stuurt een opdracht en geeft de regels terug die met * beginnen. Gooit een fout bij NO of BAD.
        List<Regel> Opdracht(string opdracht, params byte[][] letterlijk)
        {
            string tag = "M" + (++volgnummer).ToString("000");
            Schrijf(tag + " " + opdracht + "\r\n");
            List<Regel> uit = new List<Regel>();
            int lit = 0;
            while (true)
            {
                Regel r = LeesAntwoordregel();
                if (r.Tekst.StartsWith("+"))
                {
                    // De server wil het letterlijke stuk (bij zoeken met vreemde tekens)
                    if (lit < letterlijk.Length) { stroom.Write(letterlijk[lit], 0, letterlijk[lit].Length); lit++; }
                    Schrijf("\r\n");
                    continue;
                }
                if (r.Tekst.StartsWith(tag + " "))
                {
                    string rest = r.Tekst.Substring(tag.Length + 1);
                    if (rest.StartsWith("OK")) return uit;
                    throw new IOException(Foutmelding(rest));
                }
                if (r.Tekst.StartsWith("* ")) uit.Add(r);
            }
        }

        static string Foutmelding(string rest)
        {
            string r = rest.ToLowerInvariant();
            if (r.Contains("authenticat") || r.Contains("login") || r.Contains("credentials") || r.Contains("password"))
                return T("De mailserver wijst het wachtwoord af. Controleer je mailadres en wachtwoord (menu WhatsApp, Mail instellen). Bij Gmail en iCloud heb je een app-wachtwoord nodig.",
                                "The mail server rejects the password. Check your address and password (WhatsApp menu, Set up mail). Gmail and iCloud need an app password.");
            return T("De mailserver zegt: ", "The mail server says: ") + rest;
        }

        static string Quote(string s)
        {
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        // Tekst voor in een zoekopdracht: tussen aanhalingstekens, of als letterlijk stuk bij vreemde tekens
        public static string Tekst(string s)
        {
            foreach (char c in s) if (c > 127 || c == '\r' || c == '\n') return "{" + Encoding.UTF8.GetByteCount(s) + "}\0" + s;
            return Quote(s);
        }

        // ----- Opdrachten -----
        public void Login(string gebruiker, string wachtwoord)
        {
            Opdracht("LOGIN " + Quote(gebruiker) + " " + Quote(wachtwoord));
        }

        public void Selecteer(string map)
        {
            Opdracht("SELECT " + Quote(map));
        }

        public List<int> Zoek(string criteria)
        {
            // Letterlijke stukken: "{n}\0tekst" wordt "{n}" + de tekst na een +
            List<byte[]> lits = new List<byte[]>();
            string opdracht = Regex.Replace(criteria, @"\{(\d+)\}\0([^\0]*?)(?=\s|$)", delegate (Match m)
            {
                lits.Add(Encoding.UTF8.GetBytes(m.Groups[2].Value));
                return "{" + m.Groups[1].Value + "}";
            });
            // Met een letterlijk stuk moet de opdracht regel voor regel: tot aan {n}, dan wachten op +
            List<int> uit = new List<int>();
            List<Regel> regels;
            if (lits.Count == 0) regels = Opdracht("UID SEARCH " + opdracht);
            else regels = OpdrachtMetStukken("UID SEARCH CHARSET UTF-8 " + opdracht, lits);
            foreach (Regel r in regels)
                if (r.Tekst.StartsWith("* SEARCH"))
                    foreach (Match m in Regex.Matches(r.Tekst.Substring(8), @"\d+")) uit.Add(int.Parse(m.Value));
            return uit;
        }

        // Een opdracht waarin letterlijke stukken zitten: na elke {n} wacht de server met een + op de bytes
        List<Regel> OpdrachtMetStukken(string opdracht, List<byte[]> stukken)
        {
            string tag = "M" + (++volgnummer).ToString("000");
            string[] delen = Regex.Split(opdracht, @"(?<=\{\d+\})");
            List<Regel> uit = new List<Regel>();
            int lit = 0;
            Schrijf(tag + " " + delen[0] + "\r\n");
            while (true)
            {
                Regel r = LeesAntwoordregel();
                if (r.Tekst.StartsWith("+"))
                {
                    if (lit < stukken.Count) stroom.Write(stukken[lit], 0, stukken[lit].Length);
                    lit++;
                    string volgende = lit < delen.Length ? delen[lit] : "";
                    Schrijf(volgende + "\r\n");
                    continue;
                }
                if (r.Tekst.StartsWith(tag + " "))
                {
                    string rest = r.Tekst.Substring(tag.Length + 1);
                    if (rest.StartsWith("OK")) return uit;
                    throw new IOException(Foutmelding(rest));
                }
                if (r.Tekst.StartsWith("* ")) uit.Add(r);
            }
        }

        public List<Kop> Koppen(List<int> uids)
        {
            List<Kop> uit = new List<Kop>();
            if (uids.Count == 0) return uit;
            List<string> ids = new List<string>();
            foreach (int u in uids) ids.Add(u.ToString());
            List<Regel> regels = Opdracht("UID FETCH " + string.Join(",", ids.ToArray()) + " (UID FLAGS INTERNALDATE BODY.PEEK[HEADER.FIELDS (FROM TO SUBJECT DATE MESSAGE-ID CONTENT-TYPE)])");
            foreach (Regel r in regels)
            {
                if (!r.Tekst.Contains(" FETCH ")) continue;
                Kop k = new Kop();
                Match mu = Regex.Match(r.Tekst, @"\bUID (\d+)");
                if (!mu.Success) continue;
                k.Uid = int.Parse(mu.Groups[1].Value);
                k.Gelezen = Regex.IsMatch(r.Tekst, @"FLAGS \([^)]*\\Seen");
                Match md = Regex.Match(r.Tekst, "INTERNALDATE \"([^\"]+)\"");
                DateTime d;
                if (md.Success && DateTime.TryParseExact(md.Groups[1].Value.Trim(), new string[] { "d-MMM-yyyy HH:mm:ss zzz", "dd-MMM-yyyy HH:mm:ss zzz" }, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out d))
                    k.Datum = d.ToLocalTime();
                k.Velden = r.Letterlijk.Count > 0 ? Mime.Velden(Encoding.UTF8.GetString(r.Letterlijk[0])) : new List<KeyValuePair<string, string>>();
                if (k.Datum == DateTime.MinValue)
                {
                    string datum = Mime.KopVeld(k.Velden, "Date");
                    if (DateTime.TryParse(Regex.Replace(datum, @"\s*\([^)]*\)\s*$", ""), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out d)) k.Datum = d.ToLocalTime();
                }
                uit.Add(k);
            }
            return uit;
        }

        public byte[] Bericht(int uid)
        {
            foreach (Regel r in Opdracht("UID FETCH " + uid + " (BODY.PEEK[])"))
                if (r.Tekst.Contains(" FETCH ") && r.Letterlijk.Count > 0) return r.Letterlijk[0];
            throw new IOException(T("De mailserver gaf het bericht niet.", "The mail server did not return the message."));
        }

        public void MarkeerGelezen(int uid)
        {
            Opdracht("UID STORE " + uid + " +FLAGS (\\Seen)");
        }
    }

    // =================================================================
    //  MIME: een mail uit elkaar halen (tekst, html, bijlagen)
    // =================================================================
    static class Mime
    {
        public class Deel
        {
            public List<KeyValuePair<string, string>> Velden = new List<KeyValuePair<string, string>>();
            public string Tekst;          // de leesbare tekst (platte tekst, of anders uit de html)
            public string Html;
            public List<MailBijlage> Bijlagen = new List<MailBijlage>();
        }

        public static Deel Lees(byte[] ruw)
        {
            Deel d = new Deel();
            LeesIn(ruw, d, true);
            if (d.Tekst == null && d.Html != null) d.Tekst = HtmlNaarTekst(d.Html);
            return d;
        }

        static void LeesIn(byte[] ruw, Deel d, bool bovenste)
        {
            int scheiding = ZoekLegeRegel(ruw);
            string kop = Encoding.UTF8.GetString(ruw, 0, scheiding < 0 ? ruw.Length : scheiding);
            byte[] lijf = scheiding < 0 ? new byte[0] : Sub(ruw, scheiding, ruw.Length - scheiding);
            List<KeyValuePair<string, string>> velden = Velden(kop);
            if (bovenste) d.Velden = velden;
            string type = KopVeld(velden, "Content-Type");
            string hoofdtype = Regex.Match(type, @"^\s*([^;\s]+)").Groups[1].Value.ToLowerInvariant();
            string codering = KopVeld(velden, "Content-Transfer-Encoding").Trim().ToLowerInvariant();
            string dispositie = KopVeld(velden, "Content-Disposition");
            string naam = Parameter(dispositie, "filename");
            if (naam.Length == 0) naam = Parameter(type, "name");
            bool isBijlage = dispositie.TrimStart().StartsWith("attachment", StringComparison.OrdinalIgnoreCase) || (naam.Length > 0 && !hoofdtype.StartsWith("text/"));

            if (hoofdtype.StartsWith("multipart/"))
            {
                string grens = Parameter(type, "boundary");
                if (grens.Length == 0) return;
                foreach (byte[] stuk in Splits(lijf, grens)) LeesIn(stuk, d, false);
                return;
            }
            if (hoofdtype == "message/rfc822" && !isBijlage)
            {
                LeesIn(Decodeer(lijf, codering), d, false);
                return;
            }
            byte[] inhoud = Decodeer(lijf, codering);
            if (isBijlage)
            {
                MailBijlage b = new MailBijlage();
                b.Naam = naam.Length > 0 ? naam : T("bijlage", "attachment") + (d.Bijlagen.Count + 1) + Extensie(hoofdtype);
                b.Grootte = inhoud.Length; b.Inhoud = inhoud;
                d.Bijlagen.Add(b);
                return;
            }
            if (hoofdtype == "text/plain" || hoofdtype.Length == 0)
            {
                string t = NaarTekst(inhoud, Parameter(type, "charset"));
                if (d.Tekst == null || d.Tekst.Trim().Length == 0) d.Tekst = t;
            }
            else if (hoofdtype == "text/html")
            {
                if (d.Html == null) d.Html = NaarTekst(inhoud, Parameter(type, "charset"));
            }
            else if (naam.Length > 0 || hoofdtype.StartsWith("image/") || hoofdtype.StartsWith("application/"))
            {
                MailBijlage b = new MailBijlage();
                b.Naam = naam.Length > 0 ? naam : T("bijlage", "attachment") + (d.Bijlagen.Count + 1) + Extensie(hoofdtype);
                b.Grootte = inhoud.Length; b.Inhoud = inhoud;
                d.Bijlagen.Add(b);
            }
        }

        static string Extensie(string type)
        {
            switch (type)
            {
                case "image/jpeg": return ".jpg";
                case "image/png": return ".png";
                case "image/gif": return ".gif";
                case "application/pdf": return ".pdf";
                default: return ".bin";
            }
        }

        static byte[] Sub(byte[] b, int van, int lengte)
        {
            byte[] uit = new byte[Math.Max(0, lengte)];
            Array.Copy(b, van, uit, 0, uit.Length);
            return uit;
        }

        // Waar de kop ophoudt: de eerste lege regel. Geeft het begin van het lijf.
        static int ZoekLegeRegel(byte[] b)
        {
            for (int i = 0; i + 1 < b.Length; i++)
            {
                if (b[i] == '\n' && b[i + 1] == '\n') return i + 2;
                if (b[i] == '\n' && i + 2 < b.Length && b[i + 1] == '\r' && b[i + 2] == '\n') return i + 3;
            }
            return -1;
        }

        static List<byte[]> Splits(byte[] lijf, string grens)
        {
            List<byte[]> uit = new List<byte[]>();
            byte[] g = Encoding.ASCII.GetBytes("--" + grens);
            List<int> plekken = new List<int>();
            for (int i = 0; i + g.Length <= lijf.Length; i++)
            {
                if ((i == 0 || lijf[i - 1] == '\n') && Gelijk(lijf, i, g)) { plekken.Add(i); i += g.Length; }
            }
            for (int p = 0; p + 1 < plekken.Count || (p < plekken.Count && p + 1 == plekken.Count); p++)
            {
                int begin = plekken[p] + g.Length;
                // Afsluiting "--grens--"
                if (begin + 1 < lijf.Length && lijf[begin] == '-' && lijf[begin + 1] == '-') break;
                while (begin < lijf.Length && lijf[begin] != '\n') begin++;
                begin++;
                int eind = p + 1 < plekken.Count ? plekken[p + 1] : lijf.Length;
                if (eind > begin) uit.Add(Sub(lijf, begin, eind - begin));
            }
            return uit;
        }

        static bool Gelijk(byte[] b, int van, byte[] zoek)
        {
            for (int i = 0; i < zoek.Length; i++) if (b[van + i] != zoek[i]) return false;
            return true;
        }

        static byte[] Decodeer(byte[] lijf, string codering)
        {
            if (codering == "base64")
            {
                string s = Regex.Replace(Encoding.ASCII.GetString(lijf), @"[^A-Za-z0-9+/=]", "");
                try { return Convert.FromBase64String(s.Substring(0, s.Length - s.Length % 4)); } catch { return new byte[0]; }
            }
            if (codering == "quoted-printable")
            {
                string s = Encoding.ASCII.GetString(lijf);
                s = Regex.Replace(s, @"=\r?\n", "");
                MemoryStream ms = new MemoryStream();
                for (int i = 0; i < s.Length; i++)
                {
                    if (s[i] == '=' && i + 2 < s.Length && Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2]))
                    { ms.WriteByte(Convert.ToByte(s.Substring(i + 1, 2), 16)); i += 2; }
                    else ms.WriteByte((byte)s[i]);
                }
                return ms.ToArray();
            }
            return lijf;
        }

        static string NaarTekst(byte[] b, string charset)
        {
            Encoding e = Encoding.UTF8;
            try { if (!string.IsNullOrEmpty(charset)) e = Encoding.GetEncoding(charset.Trim('"', ' ')); } catch { }
            string s = e.GetString(b);
            return s.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        // ----- Kopregels -----
        public static List<KeyValuePair<string, string>> Velden(string kop)
        {
            List<KeyValuePair<string, string>> uit = new List<KeyValuePair<string, string>>();
            string ontvouwd = Regex.Replace(kop.Replace("\r\n", "\n"), @"\n[ \t]+", " ");
            foreach (string r in ontvouwd.Split('\n'))
            {
                int d = r.IndexOf(':');
                if (d <= 0) continue;
                uit.Add(new KeyValuePair<string, string>(r.Substring(0, d).Trim(), DecodeerWoorden(r.Substring(d + 1).Trim())));
            }
            return uit;
        }

        public static string KopVeld(List<KeyValuePair<string, string>> velden, string naam)
        {
            foreach (KeyValuePair<string, string> kv in velden)
                if (string.Equals(kv.Key, naam, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return "";
        }

        static string Parameter(string veld, string naam)
        {
            // name="x", name=x, en ook name*=UTF-8''x%20y
            Match m = Regex.Match(veld, @"(?:^|;)\s*" + naam + @"\*=(?:[^']*)'[^']*'([^;]+)", RegexOptions.IgnoreCase);
            if (m.Success) { try { return Uri.UnescapeDataString(m.Groups[1].Value.Trim()); } catch { } }
            m = Regex.Match(veld, @"(?:^|;)\s*" + naam + @"\s*=\s*(?:""([^""]*)""|([^;\s]+))", RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            return DecodeerWoorden(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        }

        // =?utf-8?B?...?= en =?iso-8859-1?Q?...?= in kopregels
        public static string DecodeerWoorden(string s)
        {
            if (s.IndexOf("=?") < 0) return s;
            string uit = Regex.Replace(s, @"=\?([^?]+)\?([bBqQ])\?([^?]*)\?=", delegate (Match m)
            {
                try
                {
                    Encoding e = Encoding.GetEncoding(m.Groups[1].Value);
                    byte[] b;
                    if (m.Groups[2].Value.ToUpperInvariant() == "B") b = Convert.FromBase64String(m.Groups[3].Value);
                    else b = Decodeer(Encoding.ASCII.GetBytes(m.Groups[3].Value.Replace('_', ' ')), "quoted-printable");
                    return e.GetString(b);
                }
                catch { return m.Value; }
            });
            // Spaties tussen twee gecodeerde woorden horen er niet bij
            return Regex.Replace(uit, @"(?<=\?=)\s+(?==\?)", "");
        }

        public static string NaamUitAdres(string van)
        {
            Match m = Regex.Match(van, @"^\s*""?([^""<]*?)""?\s*<([^>]+)>");
            if (m.Success && m.Groups[1].Value.Trim().Length > 0) return m.Groups[1].Value.Trim();
            return AdresUit(van);
        }

        public static string AdresUit(string van)
        {
            Match m = Regex.Match(van, @"<([^>]+)>");
            if (m.Success) return m.Groups[1].Value.Trim();
            m = Regex.Match(van, @"[^\s""<>,;]+@[^\s""<>,;]+");
            return m.Success ? m.Value : van.Trim();
        }

        // ----- HTML naar leesbare tekst -----
        public static string HtmlNaarTekst(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            string s = Regex.Replace(html, @"<(script|style|head)[^>]*>.*?</\1\s*>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<!--.*?-->", " ", RegexOptions.Singleline);
            s = Regex.Replace(s, @"<\s*(br|/p|/div|/li|/tr|/h[1-6]|/table|/blockquote)[^>]*>", "\n", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<[^>]+>", " ");
            s = WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, @"[ \t\u00a0]+", " ");
            s = Regex.Replace(s, @" *\n *", "\n");
            s = Regex.Replace(s, @"\n{3,}", "\n\n");
            return s.Trim().Replace("\n", "\r\n");
        }
    }
}
