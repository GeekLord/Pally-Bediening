// =====================================================================
//  Pally Bediening - de koppeling met Pally
//  Gemaakt door Jaap Wortel
//
//  [P01] Pally (pally.com) is een persoonlijke assistent van Pally Technologies, Inc.
//  Dit programma praat zelf met Pally, zonder Claude of ChatGPT ertussen (zelfde code als Computerhulp Maatje 0.0.0.15):
//  - Inloggen: OAuth 2.1 met eigen aanmelding (dynamic client registration) en PKCE.
//    De browser komt terug op 127.0.0.1 (een vrije poort), daar luistert het programma even.
//  - Praten: de MCP-server van Pally (https://agent.pally.com/mcp, Streamable HTTP),
//    met de tools message_pally (vraag sturen) en check_pally (antwoord ophalen als Pally nog bezig was).
//  - De sleutel staat versleuteld met Windows (alleen voor deze gebruiker) in pally.dat.
//  Pally zet achter een antwoord soms een Engels briefje voor AI-programma's ("Relay note"): dat gaat eruit.
//  Pally zelf kan niet bij deze computer: hij kan alleen tekst terugsturen. Hoe Pally toch de computer
//  bestuurt, staat in Gesprek.cs.
// =====================================================================

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using static PallyBediening.Taal;

namespace PallyBediening
{
    // Iets waar je een bericht naartoe stuurt en een antwoord van terugkrijgt: Pally zelf, of een proef-Pally.
    interface IPally
    {
        // Stuurt een bericht en wacht op het antwoord. bezig wordt aangeroepen als het lang duurt.
        string Stuur(string tekst, Func<bool> stoppen, Action<string> bezig);
    }

    class GeenToegangMeer : Exception
    {
        public GeenToegangMeer() : base(T("Pally geeft dit programma geen toegang meer. Kies in het menu Pally: Koppelen.",
                                          "Pally no longer gives this program access. In the Pally menu, choose Link.")) { }
    }

    class Pally : IPally
    {
        const string Basis = "https://agent.pally.com";
        const string McpAdres = Basis + "/mcp";
        const string Naam = "Pally Bediening";

        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        readonly object slot = new object();
        string sessieId;
        int volgnummer;

        // Jaaps wens (4 december 2026, uit Maatje): duidelijk zeggen dat Pally van andere makers is.
        public static string Verklaring
        {
            get
            {
                return T("Let op: Pally is gemaakt door Pally Technologies, niet door de maker van Pally Bediening. Dit programma geeft je vragen alleen door, en doet op je computer wat Pally vraagt. "
                       + "De maker van Pally Bediening is niet verantwoordelijk voor de antwoorden van Pally of voor wat Pally voor je doet. "
                       + "Je vragen, en wat Pally op je computer leest, gaan naar Pally, op internet. Controleer belangrijke dingen zelf. Meer staat in de privacyverklaring, in het menu Help.",
                         "Please note: Pally is made by Pally Technologies, not by the maker of Pally Bediening. This program only passes on your questions, and does on your computer what Pally asks. "
                       + "The maker of Pally Bediening is not responsible for Pally's answers or for what Pally does for you. "
                       + "Your questions, and what Pally reads on your computer, go to Pally, over the internet. Check important things yourself. More in the privacy statement, in the Help menu.");
            }
        }

        // ----- De koppeling -----
        public class Koppeling
        {
            public string ClientId;
            public string RedirectUri;
            public string AccessToken;
            public string RefreshToken;
            public DateTime VerlooptOp;
        }

        static string Pad { get { return Path.Combine(Mappen.Eigen, "pally.dat"); } }

        public static bool Gekoppeld { get { return File.Exists(Pad); } }

        static Koppeling Laad()
        {
            try
            {
                if (!File.Exists(Pad)) return null;
                byte[] b = ProtectedData.Unprotect(File.ReadAllBytes(Pad), null, DataProtectionScope.CurrentUser);
                return Json.Deserialize<Koppeling>(Encoding.UTF8.GetString(b));
            }
            catch { return null; }
        }

        static void Bewaar(Koppeling k)
        {
            File.WriteAllBytes(Pad, ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Serialize(k)), null, DataProtectionScope.CurrentUser));
        }

        public void Ontkoppel()
        {
            try { File.Delete(Pad); } catch { }
            lock (slot) sessieId = null;
        }

        static string Base64Url(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

        static string Willekeurig(int bytes)
        {
            byte[] b = new byte[bytes];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
            return Base64Url(b);
        }

        // Koppelen: opent de browser (Firefox als die er is) en wacht tot Pally terugstuurt. Geeft een tekst voor de gebruiker.
        public string Koppel(Func<bool> stoppen)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var luisteraar = new TcpListener(IPAddress.Loopback, 0);
            luisteraar.Start();
            try
            {
                int poort = ((IPEndPoint)luisteraar.LocalEndpoint).Port;
                string redirect = "http://127.0.0.1:" + poort + "/callback";

                // 1. Het programma meldt zich aan bij Pally
                var aanmelding = new Dictionary<string, object>
                {
                    { "client_name", Naam },
                    { "redirect_uris", new[] { redirect } },
                    { "grant_types", new[] { "authorization_code", "refresh_token" } },
                    { "response_types", new[] { "code" } },
                    { "token_endpoint_auth_method", "none" },
                    { "scope", "mcp" }
                };
                string antw = Post(Basis + "/mcp/oauth/register", Json.Serialize(aanmelding), "application/json");
                string clientId = (string)((Dictionary<string, object>)Json.DeserializeObject(antw))["client_id"];

                // 2. De browser openen
                string verifier = Willekeurig(32);
                string challenge;
                using (var sha = SHA256.Create()) challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
                string staat = Willekeurig(16);
                string url = Basis + "/mcp/oauth/authorize?response_type=code"
                    + "&client_id=" + Uri.EscapeDataString(clientId)
                    + "&redirect_uri=" + Uri.EscapeDataString(redirect)
                    + "&code_challenge=" + challenge + "&code_challenge_method=S256&scope=mcp"
                    + "&state=" + staat + "&resource=" + Uri.EscapeDataString(McpAdres);
                Computer.OpenWebsite(url);

                // 3. Wachten tot de browser terugkomt (hoogstens 15 minuten)
                string code = null;
                DateTime grens = DateTime.Now.AddMinutes(15);
                while (code == null)
                {
                    while (!luisteraar.Pending())
                    {
                        if (stoppen()) throw new Exception(T("Gestopt met koppelen.", "Linking stopped."));
                        if (DateTime.Now > grens) throw new Exception(T("Het duurde langer dan 15 minuten. Kies nog een keer Koppelen.", "It took longer than 15 minutes. Choose Link again."));
                        Thread.Sleep(200);
                    }
                    using (TcpClient client = luisteraar.AcceptTcpClient())
                    {
                        client.ReceiveTimeout = 10000;
                        Dictionary<string, string> p = LeesVerzoek(client);
                        if (p == null) { Schrijf(client, 404, T("Niet gevonden", "Not found"), ""); continue; }
                        string fout, terug;
                        p.TryGetValue("error", out fout);
                        p.TryGetValue("state", out terug);
                        if (!string.IsNullOrEmpty(fout))
                        {
                            Schrijf(client, 200, T("Koppelen is niet gelukt", "Linking didn't work"), T("Pally gaf geen toestemming. Ga terug naar Pally Bediening.", "Pally didn't give permission. Go back to Pally Bediening."));
                            throw new Exception(T("Pally gaf geen toestemming.", "Pally didn't give permission."));
                        }
                        if (terug != staat || !p.ContainsKey("code")) { Schrijf(client, 400, T("Onbekend verzoek", "Unknown request"), ""); continue; }
                        code = p["code"];
                        Schrijf(client, 200, T("Gekoppeld met Pally", "Linked to Pally"),
                            T("Het is gelukt. Je kunt dit tabblad sluiten en teruggaan naar Pally Bediening. ", "It worked. You can close this tab and go back to Pally Bediening. ") + Verklaring);
                    }
                }

                // 4. De code inwisselen voor de sleutel
                var k = new Koppeling { ClientId = clientId, RedirectUri = redirect };
                HaalSleutel("grant_type=authorization_code&code=" + Uri.EscapeDataString(code)
                    + "&redirect_uri=" + Uri.EscapeDataString(redirect)
                    + "&client_id=" + Uri.EscapeDataString(clientId)
                    + "&code_verifier=" + verifier
                    + "&resource=" + Uri.EscapeDataString(McpAdres), k);
                lock (slot) sessieId = null;
                Logboek.Schrijf("Gekoppeld met Pally.");
                return T("Gelukt: Pally Bediening is gekoppeld met Pally. Typ je vraag in het vak Bericht aan Pally en druk op Enter.",
                         "Done: Pally Bediening is linked to Pally. Type your question in the Message to Pally box and press Enter.");
            }
            finally { luisteraar.Stop(); }
        }

        static Dictionary<string, string> LeesVerzoek(TcpClient client)
        {
            var stroom = client.GetStream();
            var buf = new byte[8192];
            var sb = new StringBuilder();
            try
            {
                while (!sb.ToString().Contains("\r\n\r\n") && sb.Length < 65536)
                {
                    int n = stroom.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    sb.Append(Encoding.ASCII.GetString(buf, 0, n));
                }
            }
            catch { }
            string[] delen = sb.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None)[0].Split(' ');
            if (delen.Length < 2 || !delen[1].StartsWith("/callback")) return null;
            var uit = new Dictionary<string, string>();
            int vt = delen[1].IndexOf('?');
            if (vt >= 0)
                foreach (string paar in delen[1].Substring(vt + 1).Split('&'))
                {
                    int i = paar.IndexOf('=');
                    if (i > 0) uit[Uri.UnescapeDataString(paar.Substring(0, i).Replace('+', ' '))] = Uri.UnescapeDataString(paar.Substring(i + 1).Replace('+', ' '));
                }
            return uit;
        }

        // Een eenvoudige, toegankelijke pagina voor de browser (met taal, titel, kop en hoofdgebied)
        static void Schrijf(TcpClient client, int status, string kop, string tekst)
        {
            try
            {
                string html = "<!DOCTYPE html><html lang=\"" + Taal.Code + "\"><head><meta charset=\"utf-8\"><title>" + WebUtility.HtmlEncode(kop)
                    + " - Pally Bediening</title></head><body><main><h1>" + WebUtility.HtmlEncode(kop) + "</h1>"
                    + (tekst.Length > 0 ? "<p>" + WebUtility.HtmlEncode(tekst) + "</p>" : "") + "</main></body></html>";
                byte[] lijf = Encoding.UTF8.GetBytes(html);
                byte[] kopregels = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + lijf.Length + "\r\nConnection: close\r\n\r\n");
                var s = client.GetStream();
                s.Write(kopregels, 0, kopregels.Length);
                s.Write(lijf, 0, lijf.Length);
                s.Flush();
            }
            catch { }
        }

        static void HaalSleutel(string formulier, Koppeling k)
        {
            string antw = Post(Basis + "/mcp/oauth/token", formulier, "application/x-www-form-urlencoded");
            var d = (Dictionary<string, object>)Json.DeserializeObject(antw);
            k.AccessToken = (string)d["access_token"];
            object o;
            if (d.TryGetValue("refresh_token", out o) && o != null) k.RefreshToken = (string)o;
            int sec = 3600;
            if (d.TryGetValue("expires_in", out o) && o != null) sec = Convert.ToInt32(o);
            k.VerlooptOp = DateTime.UtcNow.AddSeconds(sec - 60);
            Bewaar(k);
        }

        static bool Vernieuw(Koppeling k)
        {
            if (k == null || string.IsNullOrEmpty(k.RefreshToken)) return false;
            try
            {
                HaalSleutel("grant_type=refresh_token&refresh_token=" + Uri.EscapeDataString(k.RefreshToken)
                    + "&client_id=" + Uri.EscapeDataString(k.ClientId) + "&resource=" + Uri.EscapeDataString(McpAdres), k);
                return true;
            }
            catch { return false; }
        }

        class GeenToegang : Exception { }
        class SessieWeg : Exception { }

        // Een POST voor aanmelden en sleutels; geeft de tekst terug.
        static string Post(string adres, string inhoud, string soort)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(adres);
            req.Method = "POST";
            req.ContentType = soort;
            req.UserAgent = "PallyBediening";
            req.Timeout = 60000;
            byte[] b = Encoding.UTF8.GetBytes(inhoud);
            using (var s = req.GetRequestStream()) s.Write(b, 0, b.Length);
            try
            {
                using (var r = (HttpWebResponse)req.GetResponse())
                using (var lezer = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                    return lezer.ReadToEnd();
            }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r == null) throw new Exception(T("Pally is niet bereikbaar. Werkt je internet?", "Pally can't be reached. Is your internet working?"));
                int code = (int)r.StatusCode;
                string tekst = "";
                try { using (var lezer = new StreamReader(r.GetResponseStream())) tekst = lezer.ReadToEnd(); } catch { }
                throw new Exception(T("Pally gaf een fout", "Pally gave an error") + " (" + code + "). " + (tekst.Length > 200 ? tekst.Substring(0, 200) : tekst));
            }
        }

        // Uit een event-stream: alle data-blokken, met een regelovergang ertussen
        static string UitStroom(string tekst)
        {
            var uit = new List<string>();
            var data = new StringBuilder();
            foreach (string regel in tekst.Replace("\r", "").Split('\n'))
            {
                if (regel.StartsWith("data:")) data.Append(regel.Substring(5).TrimStart());
                else if (regel.Length == 0 && data.Length > 0) { uit.Add(data.ToString()); data.Clear(); }
            }
            if (data.Length > 0) uit.Add(data.ToString());
            return string.Join("\n", uit.ToArray());
        }

        // ----- MCP -----
        Dictionary<string, object> Verzoek(Koppeling k, string methode, object parameters, bool melding, bool opnieuw = true)
        {
            if (DateTime.UtcNow > k.VerlooptOp) Vernieuw(k);
            var inhoud = new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "method", methode } };
            if (parameters != null) inhoud["params"] = parameters;
            int id = 0;
            if (!melding) { id = Interlocked.Increment(ref volgnummer); inhoud["id"] = id; }
            var koppen = new Dictionary<string, string>
            {
                { "Authorization", "Bearer " + k.AccessToken },
                { "MCP-Protocol-Version", "2025-06-18" }
            };
            string sessie;
            lock (slot) sessie = sessieId;
            if (sessie != null) koppen["Mcp-Session-Id"] = sessie;
            string tekst;
            try
            {
                tekst = PostMcp(McpAdres, Json.Serialize(inhoud), koppen);
            }
            catch (GeenToegang)
            {
                if (opnieuw && Vernieuw(k)) return Verzoek(k, methode, parameters, melding, false);
                throw;
            }
            catch (SessieWeg)
            {
                if (!opnieuw) throw new Exception(T("Pally gaf een fout (sessie verlopen).", "Pally gave an error (session expired)."));
                lock (slot) sessieId = null;
                Begin(k);
                return Verzoek(k, methode, parameters, melding, false);
            }
            if (melding) return null;
            foreach (string stuk in tekst.Split('\n'))
            {
                if (stuk.Trim().Length == 0) continue;
                var d = Json.DeserializeObject(stuk) as Dictionary<string, object>;
                if (d == null || !d.ContainsKey("id") || d["id"] == null || Convert.ToInt32(d["id"]) != id) continue;
                if (d.ContainsKey("error"))
                {
                    var f = d["error"] as Dictionary<string, object>;
                    throw new Exception(T("Pally gaf een fout: ", "Pally gave an error: ") + (f != null && f.ContainsKey("message") ? f["message"] : ""));
                }
                return d["result"] as Dictionary<string, object>;
            }
            throw new Exception(T("Pally gaf een antwoord dat ik niet begrijp.", "Pally gave an answer I don't understand."));
        }

        // Een POST naar de MCP-server. Bij 401 GeenToegang, bij 404 met een sessie SessieWeg.
        string PostMcp(string adres, string inhoud, Dictionary<string, string> koppen)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(adres);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Accept = "application/json, text/event-stream";   // MCP Streamable HTTP
            req.UserAgent = "PallyBediening";
            req.Timeout = 180000;
            req.ReadWriteTimeout = 180000;
            foreach (var kv in koppen) req.Headers[kv.Key] = kv.Value;
            byte[] b = Encoding.UTF8.GetBytes(inhoud);
            using (var s = req.GetRequestStream()) s.Write(b, 0, b.Length);
            try
            {
                using (var r = (HttpWebResponse)req.GetResponse())
                using (var lezer = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                {
                    string sessie = r.Headers["Mcp-Session-Id"];
                    if (!string.IsNullOrEmpty(sessie)) lock (slot) sessieId = sessie;
                    string tekst = lezer.ReadToEnd();
                    if ((r.ContentType ?? "").StartsWith("text/event-stream")) tekst = UitStroom(tekst);
                    else tekst = tekst.Replace("\r", "").Replace("\n", " ");
                    return tekst;
                }
            }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r == null) throw new Exception(T("Pally is niet bereikbaar. Werkt je internet?", "Pally can't be reached. Is your internet working?"));
                int code = (int)r.StatusCode;
                if (code == 401) throw new GeenToegang();
                if (code == 404 && koppen.ContainsKey("Mcp-Session-Id")) throw new SessieWeg();
                throw new Exception(T("Pally gaf een fout", "Pally gave an error") + " (" + code + ").");
            }
        }

        void Begin(Koppeling k)
        {
            var p = new Dictionary<string, object>
            {
                { "protocolVersion", "2025-06-18" },
                { "capabilities", new Dictionary<string, object>() },
                { "clientInfo", new Dictionary<string, object> { { "name", Naam }, { "version", Programma.Versie } } }
            };
            Verzoek(k, "initialize", p, false);
            Verzoek(k, "notifications/initialized", null, true);
        }

        class PallyAntwoord { public bool Klaar = true; public string TurnId; public string Tekst = ""; }

        PallyAntwoord Tool(Koppeling k, string naam, Dictionary<string, object> argumenten)
        {
            string sessie;
            lock (slot) sessie = sessieId;
            if (sessie == null) Begin(k);
            var r = Verzoek(k, "tools/call", new Dictionary<string, object> { { "name", naam }, { "arguments", argumenten } }, false);
            var sb = new StringBuilder();
            var inhoud = r != null && r.ContainsKey("content") ? r["content"] as IEnumerable : null;
            if (inhoud != null)
                foreach (var item in inhoud)
                {
                    var d = item as Dictionary<string, object>;
                    if (d != null && d.ContainsKey("text")) sb.Append(d["text"]);
                }
            string tekst = sb.ToString();
            if (r != null && r.ContainsKey("isError") && r["isError"] is bool && (bool)r["isError"])
                throw new Exception(T("Pally gaf een fout: ", "Pally gave an error: ") + ZonderBriefje(tekst));
            return LeesAntwoord(r != null && r.ContainsKey("structuredContent") ? r["structuredContent"] as Dictionary<string, object> : null, tekst);
        }

        // Pally geeft het antwoord op drie manieren (4 dec 2026 gezien in Maatje):
        // 1. als gestructureerde gegevens (structuredContent) met status, turn_id en reply;
        // 2. als JSON-tekst met dezelfde velden;
        // 3. als gewone tekst, bijvoorbeeld "Pally is still working. Call check_pally with turn_id <id>."
        static PallyAntwoord LeesAntwoord(Dictionary<string, object> pj, string tekst)
        {
            if (pj == null || !pj.ContainsKey("status"))
            {
                pj = null;
                try { pj = Json.DeserializeObject(tekst) as Dictionary<string, object>; } catch { }
            }
            if (pj == null || !pj.ContainsKey("status"))
            {
                Match bezigMet = Regex.Match(tekst, @"still\s+working.*?turn_id\W+([A-Za-z0-9_\-]+)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (bezigMet.Success) return new PallyAntwoord { Klaar = false, TurnId = bezigMet.Groups[1].Value };
                return new PallyAntwoord { Tekst = ZonderBriefje(tekst) };
            }
            var uit = new PallyAntwoord
            {
                Klaar = Convert.ToString(pj["status"]) != "working",
                TurnId = pj.ContainsKey("turn_id") ? pj["turn_id"] as string : null
            };
            var tb = new StringBuilder();
            if (pj.ContainsKey("reply") && pj["reply"] != null) tb.Append(pj["reply"]);
            var andere = pj.ContainsKey("other_messages") ? pj["other_messages"] as IEnumerable : null;
            if (andere != null)
            {
                bool eerste = true;
                foreach (var m in andere)
                {
                    var md = m as Dictionary<string, object>;
                    string t = md == null ? Convert.ToString(m)
                        : md.ContainsKey("text") ? Convert.ToString(md["text"])
                        : md.ContainsKey("reply") ? Convert.ToString(md["reply"]) : null;
                    if (string.IsNullOrWhiteSpace(t)) continue;
                    if (eerste) { tb.Append(T("\r\n\r\nAndere berichten van Pally:", "\r\n\r\nOther messages from Pally:")); eerste = false; }
                    tb.Append("\r\n- " + t);
                }
            }
            uit.Tekst = ZonderBriefje(tb.ToString());
            return uit;
        }

        // Pally zet achter een antwoord soms een Engels briefje voor AI-programma's ("Relay note (not for display): ...").
        public static string ZonderBriefje(string tekst)
        {
            if (string.IsNullOrEmpty(tekst)) return tekst ?? "";
            return Regex.Replace(tekst, @"\s*Relay note\s*\(not for display\):.*?(?=(\r?\n\s*\r?\n)|$)", "",
                RegexOptions.Singleline | RegexOptions.IgnoreCase).Trim();
        }

        // ----- Een bericht aan Pally -----
        public string Stuur(string tekst, Func<bool> stoppen, Action<string> bezig)
        {
            Koppeling k = Laad();
            if (k == null) throw new Exception(T("Pally is nog niet gekoppeld. Kies in het menu Pally: Koppelen.", "Pally isn't linked yet. In the Pally menu, choose Link."));
            try
            {
                PallyAntwoord a = Tool(k, "message_pally", new Dictionary<string, object> { { "text", tekst } });
                DateTime begin = DateTime.Now;
                bool gemeld = false;
                while (!a.Klaar && a.TurnId != null)
                {
                    for (int i = 0; i < 25 && !stoppen(); i++) Thread.Sleep(200);   // 5 seconden
                    if (stoppen()) return null;
                    if (!gemeld && (DateTime.Now - begin).TotalSeconds > 20)
                    {
                        if (bezig != null) bezig(T("Pally is nog bezig. Ik zeg het als het antwoord er is.", "Pally is still working on it. I'll tell you when the answer is in."));
                        gemeld = true;
                    }
                    if ((DateTime.Now - begin).TotalMinutes > 10)
                        throw new Exception(T("Pally heeft na 10 minuten nog geen antwoord. Misschien stuurt Pally het later in je Pally-chat.",
                                              "Pally still has no answer after 10 minutes. Pally may send it to your Pally chat later."));
                    a = Tool(k, "check_pally", new Dictionary<string, object> { { "turn_id", a.TurnId } });
                }
                return a.Tekst.Replace("\r\n", "\n").Replace("\n", "\r\n").Trim();
            }
            catch (GeenToegang)
            {
                Ontkoppel();
                throw new GeenToegangMeer();
            }
        }
    }
}
