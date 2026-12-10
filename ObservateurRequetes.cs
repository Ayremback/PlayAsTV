using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;

namespace XboxTVClient;

/// <summary>
/// Intercepte toutes les ressources et écrit méthode, URL, en-têtes, puis les 3xx avec Location.
/// </summary>
internal sealed record EtapeRedirection(DateTime Instant, int Statut, string Methode, string Url, string Location);

internal sealed class ObservateurRequetes
{
    private readonly ConfigurationClient _configuration;
    private readonly object _verrouCles = new();
    private readonly Queue<string> _ordreCles = new();
    private readonly HashSet<string> _cles = new();
    private readonly List<EtapeRedirection> _chaine = new();
    private readonly HashSet<string> _urisDocument = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _statutsDocument = new(StringComparer.Ordinal);
    private string _dernierDocumentUri = "";
    private int _dernierDocumentStatut;
    private long _sessionJusquaUtcTicks;
    private System.Threading.Timer? _minuteSession;
    private readonly Dictionary<string, string> _methodesRequete = new();
    private readonly HashSet<string> _requetesSession = new();
    private readonly Queue<string> _ordreRequetesSession = new();
    private Action? _surTokenFourni;

    public ObservateurRequetes(ConfigurationClient configuration)
    {
        _configuration = configuration;
    }

    /// <summary>Appelé une fois qu'un POST /v2/login/user a reçu le xsts_token du profil.</summary>
    public void QuandTokenFourni(Action handler) => _surTokenFourni = handler;

    /// <summary>Ouvre 60 s de relevé après une navigation vers lancement_url.</summary>
    public void OuvrirSessionLancement()
    {
        var maintenant = DateTime.UtcNow.Ticks;
        var precedente = Interlocked.Exchange(ref _sessionJusquaUtcTicks, maintenant + TimeSpan.FromSeconds(60).Ticks);
        if (precedente == 0 || maintenant >= precedente)
            Journal.Flux("[SESSION] actif");

        _minuteSession?.Dispose();
        _minuteSession = new System.Threading.Timer(FermerSession, null, TimeSpan.FromSeconds(60), Timeout.InfiniteTimeSpan);
    }

    private void FermerSession(object? _)
    {
        var echeance = Interlocked.Read(ref _sessionJusquaUtcTicks);
        if (echeance == 0 || DateTime.UtcNow.Ticks + TimeSpan.FromMilliseconds(500).Ticks < echeance)
            return;

        Interlocked.Exchange(ref _sessionJusquaUtcTicks, 0);
        Journal.Flux("[SESSION] fin");
    }

    public IReadOnlyList<EtapeRedirection> CopierChaine()
    {
        lock (_verrouCles)
            return _chaine.ToArray();
    }

    /// <summary>Dernière réponse dont la requête était un document. Statut 0 si aucune.</summary>
    public (string Uri, int Statut) DerniereReponseDocument
    {
        get
        {
            lock (_verrouCles)
                return (_dernierDocumentUri, _dernierDocumentStatut);
        }
    }

    /// <summary>Statut HTTP vu pour cette URL de document, 0 si la requête n'a pas été interceptée.</summary>
    public int StatutDocument(string uri)
    {
        lock (_verrouCles)
        {
            if (_statutsDocument.TryGetValue(uri, out var statut))
                return statut;

            var sansFragment = RetirerFragment(uri);
            if (!string.Equals(sansFragment, uri, StringComparison.Ordinal)
                && _statutsDocument.TryGetValue(sansFragment, out statut))
                return statut;

            return 0;
        }
    }

    /// <summary>Vrai si WebResourceRequested a vu cette URL comme document.</summary>
    public bool DocumentIntercepte(string uri)
    {
        lock (_verrouCles)
            return _urisDocument.Contains(uri) || _urisDocument.Contains(RetirerFragment(uri));
    }

    public async Task ActiverAsync(CoreWebView2 coeur)
    {
        // Sans filtre, WebResourceRequested ne se déclenche pour aucune URL.
        coeur.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        coeur.WebResourceRequested += SurRequete;

        // Le code HTTP et Location sont des en-têtes de réponse : ils ne sont pas sur la requête.
        coeur.WebResourceResponseReceived += SurReponse;

        try
        {
            // WebView2 ne remonte pas toujours le 3xx intermédiaire dans WebResourceResponseReceived
            // (il suit la redirection et ne livre que la réponse finale). redirectResponse du
            // protocole DevTools porte le statut et l'en-tête Location avant le suivi.
            await coeur.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
            // Sans ça, le service worker de play.xbox.com répond au document et
            // WebResourceRequested ne voit pas la navigation : l'en-tête n'est jamais posé.
            await coeur.CallDevToolsProtocolMethodAsync(
                "Network.setBypassServiceWorker",
                """{"bypass":true}""");
            coeur.GetDevToolsProtocolEventReceiver("Network.requestWillBeSent")
                .DevToolsProtocolEventReceived += SurEvenementDevTools;
            // Le document principal peut être servi par un service worker sans WebResourceRequested.
            // responseReceived porte quand même le statut HTTP.
            coeur.GetDevToolsProtocolEventReceiver("Network.responseReceived")
                .DevToolsProtocolEventReceived += SurReponseDevTools;
        }
        catch (Exception ex)
        {
            Journal.Erreur(ex, "Activation de l'observation des redirections");
        }
    }

    private void SurRequete(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var requete = e.Request;
            var document = e.ResourceContext == CoreWebView2WebResourceContext.Document;
            if (document)
            {
                lock (_verrouCles)
                {
                    if (_urisDocument.Count > 2000)
                        _urisDocument.Clear();
                    _urisDocument.Add(requete.Uri);
                }
            }

            InjecterEntetes(requete, document);
            RemplacerTokenLoginUser(requete);
            MarquerSiCible(requete.Method, requete.Uri);

            if (!_configuration.JournaliseRequetes)
                return;

            // Copie après SetHeader : le journal montre la valeur réellement posée sur la requête.
            var entetes = CopierEntetes(requete.Headers);
            var sb = new StringBuilder();
            sb.Append("REQUÊTE ").Append(requete.Method).Append(' ').AppendLine(requete.Uri);
            if (document)
                sb.AppendLine("Contexte: document");
            AjouterEntetesForces(sb, entetes, document);
            AjouterEntetes(sb, entetes, "En-têtes envoyés:");
            Journal.Ecrire(sb.ToString().TrimEnd('\r', '\n'));
        }
        catch (Exception ex)
        {
            Journal.Erreur(ex, "Journalisation d'une requête");
        }
    }

    private void InjecterEntetes(CoreWebView2WebResourceRequest requete, bool document)
    {
        if (!_configuration.Spoof)
            return;

        foreach (var entete in _configuration.Headers)
        {
            if (!DoitInjecter(entete.Key, document))
                continue;

            try
            {
                requete.Headers.SetHeader(entete.Key, entete.Value);
            }
            catch (Exception ex)
            {
                Journal.Erreur(ex, "Injection de l'en-tête " + entete.Key);
            }
        }
    }

    /// <summary>
    /// Si xsts_token est renseigné, remplace le champ JSON "token" de POST /v2/login/user
    /// et met à jour Content-Length.
    /// </summary>
    private void RemplacerTokenLoginUser(CoreWebView2WebResourceRequest requete)
    {
        var fourni = _configuration.XstsToken;
        if (string.IsNullOrEmpty(fourni))
            return;
        if (!string.Equals(requete.Method, "POST", StringComparison.OrdinalIgnoreCase))
            return;
        if (!requete.Uri.Contains("/v2/login/user", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            var flux = requete.Content;
            if (flux is null)
                return;

            string corps;
            using (var lecteur = new StreamReader(flux, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true))
            {
                if (flux.CanSeek)
                    flux.Position = 0;
                corps = lecteur.ReadToEnd();
            }

            if (string.IsNullOrWhiteSpace(corps))
                return;

            JsonNode? noeud;
            try
            {
                noeud = JsonNode.Parse(corps);
            }
            catch (JsonException)
            {
                return;
            }

            if (noeud is not JsonObject objet || !objet.ContainsKey("token"))
                return;

            objet["token"] = fourni;
            var nouveau = objet.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            var octets = Encoding.UTF8.GetBytes(nouveau);
            requete.Content = new MemoryStream(octets);
            requete.Headers.SetHeader("Content-Length", octets.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _surTokenFourni?.Invoke();
        }
        catch (Exception ex)
        {
            Journal.Erreur(ex, "Remplacement du token login/user");
        }
    }

    /// <summary>
    /// headers_scope=document : X-MS-Device-Info reste sur le document de navigation,
    /// pas sur les scripts, images et autres sous-ressources.
    /// </summary>
    private static readonly string[] DomainesAuth =
    [
        "login.live.com",
        "login.microsoftonline.com",
        "account.live.com",
        "login.microsoft.com"
    ];

    /// <summary>AUTH, SAMSUNG, STREAM ou SIGNAL. null si la requête n'est pas une cible.</summary>
    private static string? MarqueCible(string uriTexte)
    {
        if (!Uri.TryCreate(uriTexte, UriKind.Absolute, out var uri))
            return null;

        var hote = uri.IdnHost;
        if (hote.Equals("samsung.com", StringComparison.OrdinalIgnoreCase)
            || hote.EndsWith(".samsung.com", StringComparison.OrdinalIgnoreCase))
            return "SAMSUNG";

        foreach (var domaine in DomainesAuth)
        {
            if (hote.Equals(domaine, StringComparison.OrdinalIgnoreCase)
                || hote.EndsWith("." + domaine, StringComparison.OrdinalIgnoreCase))
                return "AUTH";
        }

        if (hote.Contains("gssv", StringComparison.OrdinalIgnoreCase)
            || (hote.Contains("xhome", StringComparison.OrdinalIgnoreCase)
                && (hote.Equals("xboxlive.com", StringComparison.OrdinalIgnoreCase)
                    || hote.EndsWith(".xboxlive.com", StringComparison.OrdinalIgnoreCase))))
            return "STREAM";

        if (hote.Contains("turn.", StringComparison.OrdinalIgnoreCase)
            || hote.Contains("stun.", StringComparison.OrdinalIgnoreCase)
            || hote.Contains("relay.communication", StringComparison.OrdinalIgnoreCase)
            || (hote.Contains("signal", StringComparison.OrdinalIgnoreCase)
                && (hote.Equals("xboxlive.com", StringComparison.OrdinalIgnoreCase)
                    || hote.EndsWith(".xboxlive.com", StringComparison.OrdinalIgnoreCase))))
            return "SIGNAL";

        return null;
    }

    /// <summary>Hôte et chemin seulement : la requête et la réponse ne sont pas recopiées.</summary>
    private static string UrlSansCharge(string uriTexte)
    {
        if (!Uri.TryCreate(uriTexte, UriKind.Absolute, out var uri))
            return uriTexte;

        return uri.GetLeftPart(UriPartial.Path);
    }

    private static void MarquerSiCible(string methode, string uri)
    {
        var marque = MarqueCible(uri);
        if (marque is null)
            return;

        // Le flux média et la signalisation ne gardent que l'hôte et le chemin : pas de charge utile.
        var cible = marque is "STREAM" or "SIGNAL" ? UrlSansCharge(uri) : uri;
        Journal.Marquer(marque, methode + " " + cible);
    }

    private bool DoitInjecter(string nom, bool document)
    {
        if (!string.Equals(_configuration.HeadersScope, "document", StringComparison.Ordinal))
            return true;
        if (!nom.Equals("X-MS-Device-Info", StringComparison.OrdinalIgnoreCase))
            return true;
        return document;
    }

    private void AjouterEntetesForces(StringBuilder sb, List<KeyValuePair<string, string>> entetes, bool document)
    {
        foreach (var force in _configuration.Headers)
        {
            if (!DoitInjecter(force.Key, document))
                continue;

            string? envoye = null;
            foreach (var entete in entetes)
            {
                if (!string.Equals(entete.Key, force.Key, StringComparison.OrdinalIgnoreCase))
                    continue;
                envoye = entete.Value;
                break;
            }

            if (envoye is null)
                sb.Append("En-tête forcé absent : ").AppendLine(force.Key);
            else
                sb.Append("En-tête forcé ").Append(force.Key).Append(": ").AppendLine(Nettoyer(envoye));
        }
    }

    private void SurReponse(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        try
        {
            var statut = e.Response.StatusCode;
            bool document;
            lock (_verrouCles)
                document = _urisDocument.Contains(e.Request.Uri);
            if (document)
            {
                NoterStatutDocument(e.Request.Uri, statut);
                JournalAuth.Document(e.Request.Uri, statut);
            }

            var entetes = CopierEntetes(e.Response.Headers);
            EcrireRequeteSession(e.Request.Method, e.Request.Uri, statut, entetes);
            NoterCookiesPoses(e.Request.Uri, entetes);

            if (statut is < 300 or >= 400)
                return;

            JournaliserRedirection(e.Request.Method, e.Request.Uri, statut, entetes);
        }
        catch (Exception ex)
        {
            Journal.Erreur(ex, "Journalisation d'une réponse");
        }
    }

    private void EcrireRequeteSession(
        string methode,
        string url,
        int statut,
        List<KeyValuePair<string, string>> entetes)
    {
        if (url.Length == 0 || !SessionOuverte())
            return;

        var location = Concatener(entetes, "Location");
        if (!EstNouvelleRequeteSession(statut + "\n" + url + "\n" + location))
            return;

        var sb = new StringBuilder();
        sb.Append("[REQ] ")
            .Append(methode.Length == 0 ? "?" : methode)
            .Append(' ')
            .Append(url)
            .Append(" HTTP ")
            .Append(statut.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (location.Length > 0)
        {
            sb.AppendLine();
            sb.Append("Location: ").Append(location);
        }

        foreach (var entete in entetes)
        {
            if (!entete.Key.StartsWith("x-", StringComparison.OrdinalIgnoreCase))
                continue;
            sb.AppendLine();
            sb.Append(entete.Key).Append(": ").Append(entete.Value);
        }

        Journal.Flux(sb.ToString());
    }

    private bool SessionOuverte()
    {
        var echeance = Interlocked.Read(ref _sessionJusquaUtcTicks);
        return echeance != 0 && DateTime.UtcNow.Ticks < echeance;
    }

    private bool EstNouvelleRequeteSession(string cle)
    {
        lock (_verrouCles)
        {
            if (!_requetesSession.Add(cle))
                return false;

            _ordreRequetesSession.Enqueue(cle);
            while (_ordreRequetesSession.Count > 4000)
                _requetesSession.Remove(_ordreRequetesSession.Dequeue());
            return true;
        }
    }

    private void MemoriserMethode(string requestId, string methode)
    {
        if (requestId.Length == 0 || methode.Length == 0)
            return;

        lock (_verrouCles)
        {
            if (_methodesRequete.Count > 4000)
                _methodesRequete.Clear();
            _methodesRequete[requestId] = methode;
        }
    }

    private string MethodeMemorisee(string requestId)
    {
        lock (_verrouCles)
            return _methodesRequete.TryGetValue(requestId, out var methode) ? methode : "";
    }

    private static void NoterCookiesPoses(string url, List<KeyValuePair<string, string>> entetes)
    {
        foreach (var entete in entetes)
        {
            if (!entete.Key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                continue;
            Journal.Ecrire(SecuriteJournal.DecrireCookiePose(entete.Value, url));
        }
    }

    private void SurReponseDevTools(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var document = JsonDocument.Parse(e.ParameterObjectAsJson);
            var racine = document.RootElement;
            if (!racine.TryGetProperty("response", out var reponse))
                return;

            var statut = reponse.TryGetProperty("status", out var statutJson) && statutJson.TryGetInt32(out var code)
                ? code
                : 0;
            var url = reponse.TryGetProperty("url", out var urlJson)
                ? urlJson.GetString() ?? ""
                : "";
            var requestId = racine.TryGetProperty("requestId", out var idJson)
                ? idJson.GetString() ?? ""
                : "";
            var entetes = reponse.TryGetProperty("headers", out var entetesJson)
                ? LireEntetesJson(entetesJson)
                : new List<KeyValuePair<string, string>>();
            EcrireRequeteSession(MethodeMemorisee(requestId), url, statut, entetes);

            if (!racine.TryGetProperty("type", out var typeJson))
                return;
            if (!string.Equals(typeJson.GetString(), "Document", StringComparison.Ordinal))
                return;
            if (url.Length == 0 || statut == 0)
                return;

            NoterStatutDocument(url, statut);
        }
        catch (Exception ex)
        {
            Journal.Erreur(ex, "Lecture du statut document");
        }
    }

    private void NoterStatutDocument(string uri, int statut)
    {
        lock (_verrouCles)
        {
            if (_statutsDocument.Count > 2000)
                _statutsDocument.Clear();
            _statutsDocument[uri] = statut;
            _statutsDocument[RetirerFragment(uri)] = statut;
            _dernierDocumentUri = uri;
            _dernierDocumentStatut = statut;
        }
    }

    private static string RetirerFragment(string uri)
    {
        var diese = uri.IndexOf('#');
        return diese < 0 ? uri : uri[..diese];
    }

    private void SurEvenementDevTools(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var document = JsonDocument.Parse(e.ParameterObjectAsJson);
            var racine = document.RootElement;
            var requestId = racine.TryGetProperty("requestId", out var idJson)
                ? idJson.GetString() ?? ""
                : "";
            var methode = "";
            if (racine.TryGetProperty("request", out var requete)
                && requete.TryGetProperty("method", out var methodeJson))
            {
                methode = methodeJson.GetString() ?? "";
            }

            MemoriserMethode(requestId, methode);

            // redirectResponse est émis avant le rendu : c'est la seule trace du 3xx suivi.
            if (!racine.TryGetProperty("redirectResponse", out var redirection))
                return;
            if (redirection.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                return;

            var statut = redirection.TryGetProperty("status", out var statutJson) && statutJson.TryGetInt32(out var code)
                ? code
                : 0;
            if (statut is < 300 or >= 400)
                return;

            var url = redirection.TryGetProperty("url", out var urlJson)
                ? urlJson.GetString() ?? ""
                : "";
            var entetes = redirection.TryGetProperty("headers", out var entetesJson)
                ? LireEntetesJson(entetesJson)
                : new List<KeyValuePair<string, string>>();

            JournaliserRedirection(methode, url, statut, entetes);
        }
        catch (Exception ex)
        {
            Journal.Erreur(ex, "Lecture d'une redirection");
        }
    }

    private void JournaliserRedirection(
        string methode,
        string url,
        int statut,
        List<KeyValuePair<string, string>> entetes)
    {
        var location = Concatener(entetes, "Location");
        EcrireRequeteSession(methode, url, statut, entetes);
        if (!EstNouvelle(statut + "\n" + url + "\n" + location))
            return;

        SecuriteJournal.PublierSignaux(url, null);
        SecuriteJournal.PublierSignaux(location, null);

        lock (_verrouCles)
        {
            _chaine.Add(new EtapeRedirection(DateTime.Now, statut, methode, url, location));
        }

        var sb = new StringBuilder();
        sb.Append("REDIRECTION ").Append(statut).AppendLine();
        sb.Append("Méthode: ").AppendLine(methode.Length == 0 ? "(non fournie)" : methode);
        sb.Append("URL: ").AppendLine(url);
        sb.Append("Location: ").AppendLine(location.Length == 0 ? "(absente)" : location);
        AjouterEntetes(sb, entetes, "En-têtes:");
        if (_configuration.JournaliseRedirections)
            Journal.Ecrire(sb.ToString().TrimEnd('\r', '\n'));
    }

    /// <summary>
    /// WebResourceResponseReceived et DevTools peuvent décrire la même redirection.
    /// </summary>
    private bool EstNouvelle(string cle)
    {
        lock (_verrouCles)
        {
            if (!_cles.Add(cle))
                return false;

            _ordreCles.Enqueue(cle);
            while (_ordreCles.Count > 2000)
            {
                _cles.Remove(_ordreCles.Dequeue());
                if (_chaine.Count > 2000)
                    _chaine.RemoveAt(0);
            }

            return true;
        }
    }

    private static void AjouterEntetes(StringBuilder sb, List<KeyValuePair<string, string>> entetes, string titre)
    {
        if (entetes.Count == 0)
        {
            sb.Append(titre).AppendLine(" (aucun)");
            return;
        }

        sb.AppendLine(titre);
        foreach (var entete in entetes)
            sb.Append("  ").Append(entete.Key).Append(": ").AppendLine(Nettoyer(entete.Value));
    }

    private static List<KeyValuePair<string, string>> CopierEntetes(IEnumerable<KeyValuePair<string, string>>? source)
    {
        // L'itérateur COM des en-têtes WebView2 ne se parcourt qu'une fois.
        var liste = new List<KeyValuePair<string, string>>();
        if (source is null)
            return liste;

        foreach (var entete in source)
            liste.Add(new KeyValuePair<string, string>(entete.Key, entete.Value));
        return liste;
    }

    private static List<KeyValuePair<string, string>> LireEntetesJson(JsonElement entetes)
    {
        var liste = new List<KeyValuePair<string, string>>();
        if (entetes.ValueKind != JsonValueKind.Object)
            return liste;

        foreach (var propriete in entetes.EnumerateObject())
        {
            var valeur = propriete.Value.ValueKind == JsonValueKind.String
                ? propriete.Value.GetString() ?? ""
                : propriete.Value.ToString();
            liste.Add(new KeyValuePair<string, string>(propriete.Name, valeur));
        }

        return liste;
    }

    private static string Concatener(List<KeyValuePair<string, string>> entetes, string nom)
    {
        string? resultat = null;
        foreach (var entete in entetes)
        {
            if (!string.Equals(entete.Key, nom, StringComparison.OrdinalIgnoreCase))
                continue;

            resultat = resultat is null ? entete.Value : resultat + ", " + entete.Value;
        }

        return resultat ?? "";
    }

    private static string Nettoyer(string? valeur)
    {
        if (string.IsNullOrEmpty(valeur))
            return "";

        return valeur.Replace("\r", "\\r").Replace("\n", "\\n");
    }
}
