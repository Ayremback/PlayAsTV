using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PlayAsTV;

/// <summary>Profil externe : UA, en-têtes forcés, environnement JS attendu et URL du flux.</summary>
internal sealed class ConfigurationClient
{
    private static readonly HashSet<string> ModesCollecte = new(StringComparer.OrdinalIgnoreCase)
    {
        "complet",
        "redirections",
        "silence"
    };

    private static readonly HashSet<string> PorteesEntetes = new(StringComparer.OrdinalIgnoreCase)
    {
        "all",
        "document"
    };

    public required string Chemin { get; init; }

    /// <summary>false : UA WebView2 d'origine, aucun en-tête forcé, aucune injection JS.</summary>
    public required bool Spoof { get; init; }

    /// <summary>false : ne pas renvoyer la fenêtre principale au flux en quittant un domaine d'authentification.</summary>
    public required bool AutoRetour { get; init; }

    /// <summary>Vrai si le processus a été lancé avec --cookies-tiers=autoriser.</summary>
    public required bool CookiesTiersAutorises { get; init; }

    public required string UserAgent { get; init; }
    public required string UaSuffixToken { get; init; }
    public required IReadOnlyDictionary<string, string> Headers { get; init; }
    public required EnvironnementJs JsEnv { get; init; }
    public required string StreamUrl { get; init; }

    /// <summary>Fiche du jeu. Vide tant que le profil n'en a pas enregistré.</summary>
    public required string FicheUrl { get; set; }

    /// <summary>Bibliothèque Xbox. Par défaut la page Jouer française.</summary>
    public required string BibliothequeUrl { get; set; }

    /// <summary>Page de lancement officielle. Vide tant que le profil n'en donne pas.</summary>
    public required string LancementUrl { get; set; }

    /// <summary>complet, redirections ou silence.</summary>
    public required string CollectMode { get; init; }

    /// <summary>all : tous les en-têtes sur chaque requête. document : X-MS-Device-Info seulement sur le document.</summary>
    public required string HeadersScope { get; init; }

    /// <summary>true : injecter le pont Tizen avant les scripts de page.</summary>
    public required bool JsBridge { get; init; }

    /// <summary>
    /// Token XSTS (souvent préfixé XBL3.0) fourni par le profil.
    /// S'il est non vide, il remplace le champ token de POST /v2/login/user.
    /// </summary>
    public required string XstsToken { get; init; }

    /// <summary>user_agent concaténé à ua_suffix_token, sans troncature ni trim.</summary>
    public string UserAgentEffectif => UserAgent + UaSuffixToken;

    public bool JournaliseRequetes =>
        string.Equals(CollectMode, "complet", StringComparison.OrdinalIgnoreCase);

    public bool JournaliseRedirections =>
        !string.Equals(CollectMode, "silence", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// --profil=nom pointe vers profils\nom.json à côté de l'exécutable.
    /// Sans argument, config.json au même endroit.
    /// </summary>
    public static ConfigurationClient Charger(string[] arguments)
    {
        var (chemin, cookiesTiers) = ResoudreChemin(arguments);
        if (!File.Exists(chemin))
            throw new ConfigurationInvalideException("Configuration file not found: " + chemin);

        string texte;
        try
        {
            texte = File.ReadAllText(chemin);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ConfigurationInvalideException($"Cannot read {chemin} : {ex.Message}");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(texte, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Disallow,
                AllowTrailingCommas = false
            });
        }
        catch (JsonException ex)
        {
            throw new ConfigurationInvalideException(
                $"Invalid JSON in {chemin} (line {ex.LineNumber}, position {ex.BytePositionInLine}) : {ex.Message}");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new ConfigurationInvalideException($"Root of {chemin} must be a JSON object.");

            return Lire(document.RootElement, chemin, cookiesTiers);
        }
    }

    /// <summary>Argument Chromium déjà cité, pour AdditionalBrowserArguments.</summary>
    public string ArgumentNavigateurUserAgent()
    {
        var echappe = UserAgentEffectif.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return "--user-agent=\"" + echappe + "\"";
    }

    /// <summary>
    /// Arguments passés à AdditionalBrowserArguments.
    /// --cookies-tiers=autoriser y est recopié et accompagné des interrupteurs qui relâchent les cookies tiers.
    /// </summary>
    public string ArgumentsNavigateur()
    {
        var parties = new List<string>();
        if (Spoof)
            parties.Add(ArgumentNavigateurUserAgent());
        if (CookiesTiersAutorises)
            parties.Add("--cookies-tiers=autoriser --disable-features=ThirdPartyStoragePartitioning,TrackingProtection3pcd");
        return string.Join(' ', parties);
    }

    /// <summary>Écrit fiche_url dans le profil actif sans toucher aux autres champs.</summary>
    public void EnregistrerFicheUrl(string url)
    {
        EcrireChampUrl("fiche_url", url);
        FicheUrl = url;
    }

    /// <summary>Écrit bibliotheque_url dans le profil actif sans toucher aux autres champs.</summary>
    public void EnregistrerBibliothequeUrl(string url)
    {
        EcrireChampUrl("bibliotheque_url", url);
        BibliothequeUrl = url;
    }

    private void EcrireChampUrl(string champ, string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ConfigurationInvalideException($"{champ} invalid: '{url}'. Absolute http or https URL required.");

        var texte = File.ReadAllText(Chemin);
        if (JsonNode.Parse(texte) is not JsonObject noeud)
            throw new ConfigurationInvalideException("Root of " + Chemin + " must be a JSON object.");

        noeud[champ] = url;
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
        File.WriteAllText(Chemin, noeud.ToJsonString(options) + Environment.NewLine);
    }

    private static (string Chemin, bool CookiesTiers) ResoudreChemin(string[] arguments)
    {
        string? profil = null;
        var cookiesTiers = false;
        for (var i = 1; i < arguments.Length; i++)
        {
            var argument = arguments[i];
            if (argument.StartsWith("--cookies-tiers=", StringComparison.OrdinalIgnoreCase))
            {
                if (cookiesTiers)
                    throw new ConfigurationInvalideException("--cookies-tiers was specified more than once.");
                if (!argument.Equals("--cookies-tiers=autoriser", StringComparison.OrdinalIgnoreCase))
                {
                    throw new ConfigurationInvalideException(
                        "Unknown --cookies-tiers value. Accepted: autoriser.");
                }

                cookiesTiers = true;
                continue;
            }

            if (!argument.StartsWith("--profil=", StringComparison.Ordinal))
                throw new ConfigurationInvalideException("Unknown argument: " + argument);

            if (profil is not null)
                throw new ConfigurationInvalideException("--profil was specified more than once.");

            profil = argument["--profil=".Length..];
            if (!NomProfilValide(profil))
            {
                throw new ConfigurationInvalideException(
                    "Invalid profile name. Example: --profil=tizen8");
            }
        }

        // Single-file : AppContext.BaseDirectory est le dossier d'extraction temporaire.
        // Les JSON restent à côté de l'exécutable lancé.
        var processus = Environment.ProcessPath;
        var dossierProcessus = string.IsNullOrEmpty(processus) ? null : Path.GetDirectoryName(processus);
        var racine = string.IsNullOrEmpty(dossierProcessus) ? AppContext.BaseDirectory : dossierProcessus;
        if (profil is null)
            return (Path.Combine(racine, "config.json"), cookiesTiers);

        var fichier = profil.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? profil
            : profil + ".json";
        return (Path.Combine(racine, "profils", fichier), cookiesTiers);
    }

    private static bool NomProfilValide(string nom)
    {
        if (string.IsNullOrWhiteSpace(nom) || nom is "." or ".." || nom.Contains("..", StringComparison.Ordinal))
            return false;

        foreach (var caractere in nom)
        {
            if (char.IsLetterOrDigit(caractere) || caractere is '_' or '-' or '.')
                continue;
            return false;
        }

        return true;
    }

    private static ConfigurationClient Lire(JsonElement racine, string chemin, bool cookiesTiers)
    {
        var url = LireTexte(racine, "stream_url", chemin, autoriseVide: false);
        var fiche = LireFiche(racine, chemin);
        var bibliotheque = LireBibliotheque(racine, chemin);
        var lancement = LireLancement(racine, chemin);
        var mode = LireTexte(racine, "collect_mode", chemin, autoriseVide: false);
        var spoof = LireSpoof(racine, chemin);
        var autoRetour = LireBooleen(racine, "auto_retour", chemin, defaut: true);
        var jsBridge = LireBooleen(racine, "js_bridge", chemin, defaut: false);
        var xstsToken = LireXstsToken(racine, chemin);

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ConfigurationInvalideException($"Invalid stream_url in {chemin} : '{url}'. Absolute http or https URL required.");

        if (!ModesCollecte.Contains(mode))
        {
            throw new ConfigurationInvalideException(
                $"Invalid collect_mode in {chemin} : '{mode}'. Accepted: complet, redirections, silence.");
        }

        if (!spoof)
        {
            return new ConfigurationClient
            {
                Chemin = chemin,
                Spoof = false,
                AutoRetour = autoRetour,
                CookiesTiersAutorises = cookiesTiers,
                UserAgent = "",
                UaSuffixToken = "",
                Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                JsEnv = EnvironnementNeutre,
                StreamUrl = url,
                FicheUrl = fiche,
                BibliothequeUrl = bibliotheque,
                LancementUrl = lancement,
                CollectMode = mode.ToLowerInvariant(),
                HeadersScope = "all",
                JsBridge = jsBridge,
                XstsToken = xstsToken
            };
        }

        var userAgent = LireTexte(racine, "user_agent", chemin, autoriseVide: false);
        var suffixe = LireTexte(racine, "ua_suffix_token", chemin, autoriseVide: true);
        return new ConfigurationClient
        {
            Chemin = chemin,
            Spoof = true,
            AutoRetour = autoRetour,
            CookiesTiersAutorises = cookiesTiers,
            UserAgent = userAgent,
            UaSuffixToken = suffixe,
            Headers = LireEntetes(racine, chemin),
            JsEnv = LireEnvironnement(racine, chemin),
            StreamUrl = url,
            FicheUrl = fiche,
            BibliothequeUrl = bibliotheque,
            LancementUrl = lancement,
            CollectMode = mode.ToLowerInvariant(),
            HeadersScope = LirePortee(racine, chemin),
            JsBridge = jsBridge,
            XstsToken = xstsToken
        };
    }

    private static string LireXstsToken(JsonElement racine, string chemin)
    {
        if (!racine.TryGetProperty("xsts_token", out var valeur))
            return "";
        if (valeur.ValueKind != JsonValueKind.String)
            throw new ConfigurationInvalideException($"xsts_token must be a string in {chemin}.");
        return valeur.GetString() ?? "";
    }

    private static string LireFiche(JsonElement racine, string chemin)
    {
        if (!racine.TryGetProperty("fiche_url", out var valeur))
            return "";
        if (valeur.ValueKind != JsonValueKind.String)
            throw new ConfigurationInvalideException($"fiche_url must be a string in {chemin}.");

        var texte = valeur.GetString() ?? "";
        if (texte.Length == 0)
            return "";
        if (!Uri.TryCreate(texte, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new ConfigurationInvalideException(
                $"Invalid fiche_url in {chemin} : '{texte}'. Absolute http or https URL required, or empty string.");
        }

        return texte;
    }

    private const string BibliothequeParDefaut = "https://www.xbox.com/fr-FR/play";

    private static string LireBibliotheque(JsonElement racine, string chemin)
    {
        if (!racine.TryGetProperty("bibliotheque_url", out var valeur))
            return BibliothequeParDefaut;
        if (valeur.ValueKind != JsonValueKind.String)
            throw new ConfigurationInvalideException($"bibliotheque_url must be a string in {chemin}.");

        var texte = valeur.GetString() ?? "";
        if (texte.Length == 0)
            return BibliothequeParDefaut;
        if (!Uri.TryCreate(texte, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new ConfigurationInvalideException(
                $"Invalid bibliotheque_url in {chemin} : '{texte}'. Absolute http or https URL required.");
        }

        return texte;
    }

    private static string LireLancement(JsonElement racine, string chemin)
    {
        if (!racine.TryGetProperty("lancement_url", out var valeur))
            return "";
        if (valeur.ValueKind != JsonValueKind.String)
            throw new ConfigurationInvalideException($"lancement_url must be a string in {chemin}.");

        var texte = valeur.GetString() ?? "";
        if (texte.Length == 0)
            return "";
        if (!Uri.TryCreate(texte, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new ConfigurationInvalideException(
                $"Invalid lancement_url in {chemin} : '{texte}'. Absolute http or https URL required, or empty string.");
        }

        return texte;
    }

    private static bool LireBooleen(JsonElement racine, string champ, string chemin, bool defaut)
    {
        if (!racine.TryGetProperty(champ, out var valeur))
            return defaut;
        if (valeur.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new ConfigurationInvalideException($"{champ} must be a boolean in {chemin}.");
        return valeur.GetBoolean();
    }

    private static bool LireSpoof(JsonElement racine, string chemin)
    {
        if (!racine.TryGetProperty("spoof", out var valeur))
            return true;
        if (valeur.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new ConfigurationInvalideException($"spoof must be a boolean in {chemin}.");
        return valeur.GetBoolean();
    }

    private static readonly EnvironnementJs EnvironnementNeutre = new()
    {
        ScreenWidth = 1,
        ScreenHeight = 1,
        MaxTouchPoints = 0,
        Platform = "",
        DevicePixelRatio = 1,
        UaBrands = Array.Empty<MarqueUa>()
    };

    private static string LirePortee(JsonElement racine, string chemin)
    {
        if (!racine.TryGetProperty("headers_scope", out var valeur))
            return "all";
        if (valeur.ValueKind != JsonValueKind.String)
            throw new ConfigurationInvalideException($"headers_scope must be a string in {chemin}.");

        var portee = (valeur.GetString() ?? "").Trim().ToLowerInvariant();
        if (!PorteesEntetes.Contains(portee))
        {
            throw new ConfigurationInvalideException(
                $"Invalid headers_scope in {chemin} : '{valeur.GetString()}'. Accepted: all, document.");
        }

        return portee;
    }

    private static Dictionary<string, string> LireEntetes(JsonElement racine, string chemin)
    {
        if (!racine.TryGetProperty("headers", out var entetes))
            throw new ConfigurationInvalideException($"Missing field in {chemin}: headers");
        if (entetes.ValueKind != JsonValueKind.Object)
            throw new ConfigurationInvalideException($"headers must be an object in {chemin}.");

        var resultat = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var propriete in entetes.EnumerateObject())
        {
            if (propriete.Value.ValueKind != JsonValueKind.String)
                throw new ConfigurationInvalideException($"Header value for '{propriete.Name}' must be a string in {chemin}.");

            var valeur = propriete.Value.GetString() ?? "";
            if (propriete.Name.Length == 0 || propriete.Name.IndexOfAny(['\r', '\n', ':']) >= 0)
                throw new ConfigurationInvalideException($"Invalid header name in {chemin}: '{propriete.Name}'.");
            if (valeur.IndexOfAny(['\r', '\n']) >= 0)
                throw new ConfigurationInvalideException($"Invalid header value for '{propriete.Name}' in {chemin}.");

            resultat[propriete.Name] = valeur;
        }

        return resultat;
    }

    private static EnvironnementJs LireEnvironnement(JsonElement racine, string chemin)
    {
        if (!racine.TryGetProperty("js_env", out var environnement))
            throw new ConfigurationInvalideException($"Missing field in {chemin} : js_env");
        if (environnement.ValueKind != JsonValueKind.Object)
            throw new ConfigurationInvalideException($"js_env must be an object in {chemin}.");

        return new EnvironnementJs
        {
            ScreenWidth = LireEntierPositif(environnement, "screen_width", chemin),
            ScreenHeight = LireEntierPositif(environnement, "screen_height", chemin),
            MaxTouchPoints = LireEntierOptionnel(environnement, "max_touch_points", chemin, minimum: 0, defaut: 0),
            Platform = LireTexteOptionnel(environnement, "platform", chemin, "Linux armv8l"),
            DevicePixelRatio = LireDoubleOptionnel(environnement, "device_pixel_ratio", chemin, 1),
            UaBrands = LireMarques(environnement, chemin)
        };
    }

    private static List<MarqueUa> LireMarques(JsonElement environnement, string chemin)
    {
        if (!environnement.TryGetProperty("ua_brands", out var marques))
            throw new ConfigurationInvalideException($"Missing field in {chemin} : js_env.ua_brands");
        if (marques.ValueKind != JsonValueKind.Array || marques.GetArrayLength() == 0)
            throw new ConfigurationInvalideException($"js_env.ua_brands must be a non-empty array in {chemin}.");

        var liste = new List<MarqueUa>();
        var index = 0;
        foreach (var element in marques.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
                throw new ConfigurationInvalideException($"js_env.ua_brands[{index}] must be an object in {chemin}.");

            var marque = LireTexte(element, "brand", chemin, autoriseVide: false);
            var version = LireVersionMarque(element, chemin, index);
            liste.Add(new MarqueUa { Brand = marque, Version = version });
            index++;
        }

        return liste;
    }

    private static string LireVersionMarque(JsonElement element, string chemin, int index)
    {
        if (!element.TryGetProperty("version", out var valeur))
            throw new ConfigurationInvalideException($"Missing field in {chemin} : js_env.ua_brands[{index}].version");

        var version = valeur.ValueKind switch
        {
            JsonValueKind.String => valeur.GetString() ?? "",
            JsonValueKind.Number => valeur.TryGetInt32(out var entier)
                ? entier.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : valeur.GetRawText(),
            _ => ""
        };

        if (version.Length == 0)
            throw new ConfigurationInvalideException($"js_env.ua_brands[{index}].version is empty in {chemin}.");
        return version;
    }

    private static string LireTexteOptionnel(JsonElement objet, string champ, string chemin, string defaut)
    {
        if (!objet.TryGetProperty(champ, out var valeur))
            return defaut;
        if (valeur.ValueKind != JsonValueKind.String)
            throw new ConfigurationInvalideException($"Field js_env.{champ} must be a string in {chemin}.");

        var texte = valeur.GetString() ?? "";
        return texte.Length == 0 ? defaut : texte;
    }

    private static int LireEntierOptionnel(JsonElement objet, string champ, string chemin, int minimum, int defaut)
    {
        if (!objet.TryGetProperty(champ, out _))
            return defaut;
        return LireEntier(objet, champ, chemin, minimum);
    }

    private static double LireDoubleOptionnel(JsonElement objet, string champ, string chemin, double defaut)
    {
        if (!objet.TryGetProperty(champ, out var valeur))
            return defaut;
        if (valeur.ValueKind != JsonValueKind.Number || !valeur.TryGetDouble(out var nombre) || nombre <= 0 || double.IsNaN(nombre))
            throw new ConfigurationInvalideException($"js_env.{champ} must be a strictly positive number in {chemin}.");
        return nombre;
    }

    private static string LireTexte(JsonElement racine, string champ, string chemin, bool autoriseVide)
    {
        if (!racine.TryGetProperty(champ, out var valeur))
            throw new ConfigurationInvalideException($"Missing field in {chemin} : {champ}");
        if (valeur.ValueKind != JsonValueKind.String)
            throw new ConfigurationInvalideException($"Field {champ} must be a string in {chemin}.");

        var texte = valeur.GetString() ?? "";
        if (!autoriseVide && texte.Length == 0)
            throw new ConfigurationInvalideException($"Field {champ} is empty in {chemin}.");
        return texte;
    }

    private static int LireEntierPositif(JsonElement objet, string champ, string chemin)
    {
        return LireEntier(objet, champ, chemin, minimum: 1);
    }

    private static int LireEntier(JsonElement objet, string champ, string chemin, int minimum)
    {
        if (!objet.TryGetProperty(champ, out var valeur))
            throw new ConfigurationInvalideException($"Missing field in {chemin} : js_env.{champ}");
        if (valeur.ValueKind != JsonValueKind.Number || !valeur.TryGetInt32(out var nombre))
            throw new ConfigurationInvalideException($"js_env.{champ} doit être un entier in {chemin}.");
        if (nombre < minimum)
            throw new ConfigurationInvalideException($"js_env.{champ} doit être ≥ {minimum} in {chemin}.");
        return nombre;
    }
}

internal sealed class EnvironnementJs
{
    public required int ScreenWidth { get; init; }
    public required int ScreenHeight { get; init; }
    public required int MaxTouchPoints { get; init; }
    public required string Platform { get; init; }
    public required double DevicePixelRatio { get; init; }
    public required IReadOnlyList<MarqueUa> UaBrands { get; init; }
}

internal sealed class ConfigurationInvalideException : Exception
{
    public ConfigurationInvalideException(string message) : base(message)
    {
    }
}
