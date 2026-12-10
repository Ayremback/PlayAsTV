using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace XboxTVClient;

/// <summary>
/// Charge Inject.js et y substitue les jetons depuis le profil.
/// Le script ne contient aucune valeur d'environnement : elles arrivent toutes ici.
/// </summary>
internal static class Spoof
{
    private const string NomRessource = "XboxTVClient.Inject.js";

    public static string Construire(ConfigurationClient configuration)
    {
        var environnement = configuration.JsEnv;
        var versionComplete = VersionComplete(configuration.UserAgentEffectif, environnement.UaBrands);
        var remplacements = new Dictionary<string, string>
        {
            ["{{SCREEN_WIDTH}}"] = environnement.ScreenWidth.ToString(CultureInfo.InvariantCulture),
            ["{{SCREEN_HEIGHT}}"] = environnement.ScreenHeight.ToString(CultureInfo.InvariantCulture),
            ["{{MAX_TOUCH}}"] = environnement.MaxTouchPoints.ToString(CultureInfo.InvariantCulture),
            ["{{DPR}}"] = environnement.DevicePixelRatio.ToString(CultureInfo.InvariantCulture),
            ["{{UA}}"] = JsonSerializer.Serialize(configuration.UserAgentEffectif),
            ["{{PLATFORM}}"] = JsonSerializer.Serialize(environnement.Platform),
            ["{{PLATFORM_VERSION}}"] = JsonSerializer.Serialize(VersionPlateforme(configuration.UserAgentEffectif)),
            ["{{BRANDS}}"] = FormaterMarques(environnement.UaBrands, versionComplete: null),
            ["{{FULL_VERSION_LIST}}"] = FormaterMarques(environnement.UaBrands, versionComplete),
            ["{{UA_FULL_VERSION}}"] = JsonSerializer.Serialize(versionComplete),
            // Contrat userAgentData : mobile faux, architecture ARM 64 bits, modèle vide.
            ["{{ARCHITECTURE}}"] = JsonSerializer.Serialize("arm"),
            ["{{BITNESS}}"] = JsonSerializer.Serialize("64"),
            ["{{MODEL}}"] = JsonSerializer.Serialize(""),
            ["{{MOBILE}}"] = "false"
        };

        var script = LireModele();
        foreach (var paire in remplacements.OrderByDescending(p => p.Key.Length))
            script = script.Replace(paire.Key, paire.Value, StringComparison.Ordinal);

        var reste = Regex.Match(script, @"\{\{[A-Z0-9_]+\}\}");
        if (reste.Success)
            throw new InvalidOperationException("Jeton non remplacé dans Inject.js : " + reste.Value);

        return script;
    }

    public static string FormaterMarques(IReadOnlyList<MarqueUa> marques, string? versionComplete)
    {
        var liste = new List<Dictionary<string, string>>(marques.Count);
        foreach (var marque in marques)
        {
            liste.Add(new Dictionary<string, string>
            {
                ["brand"] = marque.Brand,
                ["version"] = VersionListe(marque, versionComplete)
            });
        }

        return JsonSerializer.Serialize(liste);
    }

    private static string VersionListe(MarqueUa marque, string? versionComplete)
    {
        if (versionComplete is null || marque.Version.Contains('.'))
            return marque.Version;

        if (EstMarquePrincipale(marque))
            return versionComplete;

        return marque.Version + ".0.0.0";
    }

    private static string VersionComplete(string userAgent, IReadOnlyList<MarqueUa> marques)
    {
        var principale = marques.FirstOrDefault(EstMarquePrincipale) ?? marques[0];
        if (principale.Version.Contains('.'))
            return principale.Version;

        var trouvee = Regex.Match(
            userAgent,
            @"\b" + Regex.Escape(principale.Version) + @"\.\d+\.\d+\.\d+\b");
        return trouvee.Success ? trouvee.Value : principale.Version + ".0.0.0";
    }

    private static bool EstMarquePrincipale(MarqueUa marque)
    {
        return marque.Brand.Equals("Chromium", StringComparison.OrdinalIgnoreCase)
            || marque.Brand.Equals("Google Chrome", StringComparison.OrdinalIgnoreCase)
            || marque.Brand.Equals("Chrome", StringComparison.OrdinalIgnoreCase);
    }

    private static string VersionPlateforme(string userAgent)
    {
        var tizen = Regex.Match(userAgent, @"Tizen\s+(\d+(?:\.\d+)*)", RegexOptions.IgnoreCase);
        return tizen.Success ? tizen.Groups[1].Value : "";
    }

    private static string LireModele()
    {
        var flux = Assembly.GetExecutingAssembly().GetManifestResourceStream(NomRessource);
        if (flux is null)
            throw new InvalidOperationException("Ressource embarquée introuvable : " + NomRessource);

        using (flux)
        using (var lecteur = new StreamReader(flux))
            return lecteur.ReadToEnd();
    }
}

internal sealed class MarqueUa
{
    public required string Brand { get; init; }
    public required string Version { get; init; }
}
