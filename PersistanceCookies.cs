using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace XboxTVClient;

/// <summary>
/// Compare les cookies du profil WebView2 avec le relevé écrit à l'arrêt précédent.
/// Les valeurs des cookies du site ne sont pas journalisées.
/// </summary>
internal static class PersistanceCookies
{
    private const string NomMarqueur = "XboxTVClient.persistance";
    private const string DomaineMarqueur = ".play.xbox.com";

    private static string CheminReleve => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "XboxTVClient",
        "cookies-releve.json");

    public static async Task VerifierAuDemarrageAsync(CoreWebView2CookieManager gestionnaire)
    {
        try
        {
            var actuels = await LireAsync(gestionnaire);
            var precedent = LireReleve();
            if (precedent is null)
            {
                Journal.Ecrire("Cookies : premier démarrage, aucun relevé précédent. Un marqueur persistant est posé pour le prochain lancement.");
            }
            else
            {
                var persistants = precedent.Cookies.Where(c => !c.Session).ToList();
                var retrouves = persistants.Count(c => Contient(actuels, c));
                Journal.Ecrire(
                    $"Cookies : {retrouves}/{persistants.Count} cookies persistants du relevé du {precedent.Instant:yyyy-MM-dd HH:mm:ss} sont encore présents. " +
                    $"{precedent.Cookies.Count(c => c.Session)} cookies de session de ce relevé ne sont pas exigés.");

                var marqueur = actuels.FirstOrDefault(c =>
                    c.Name.Equals(NomMarqueur, StringComparison.Ordinal) &&
                    c.Valeur.Equals(precedent.Marqueur, StringComparison.Ordinal));
                if (marqueur is not null)
                    Journal.Ecrire("Cookies : le marqueur posé avant l'arrêt est intact. Les cookies survivent à l'arrêt et au relancement.");
                else if (persistants.Count == 0)
                    Journal.Ecrire("Cookies : le relevé précédent ne contenait aucun cookie persistant à comparer.");
                else
                    Journal.Ecrire("Cookies : le marqueur de l'arrêt précédent est absent. La persistance n'est pas confirmée.");
            }

            var valeur = Guid.NewGuid().ToString("N");
            var cookie = gestionnaire.CreateCookie(NomMarqueur, valeur, DomaineMarqueur, "/");
            cookie.IsSecure = true;
            cookie.Expires = DateTime.UtcNow.AddYears(1);
            gestionnaire.AddOrUpdateCookie(cookie);

            var apres = await LireAsync(gestionnaire);
            EcrireReleve(apres, valeur);
            Journal.Ecrire("Cookies : marqueur enregistré pour la prochaine vérification (" + actuels.Count + " cookies lus au démarrage).");
        }
        catch (Exception ex)
        {
            Journal.Erreur(ex, "Vérification des cookies");
        }
    }

    /// <summary>
    /// Vrai s'il existe au moins un cookie de site sur xboxlive.com ou play.xbox.com.
    /// Le marqueur interne de persistance ne compte pas.
    /// </summary>
    public static async Task<bool> SessionPresenteAsync(CoreWebView2CookieManager gestionnaire)
    {
        var cookies = await gestionnaire.GetCookiesAsync("");
        foreach (var cookie in cookies)
        {
            if (cookie.Name.Equals(NomMarqueur, StringComparison.Ordinal))
                continue;
            if (DomaineSession(cookie.Domain))
                return true;
        }

        return false;
    }

    public static void Purger(CoreWebView2CookieManager gestionnaire)
    {
        gestionnaire.DeleteAllCookies();
        EcrireReleve(new List<EmpreinteCookie>(), "");
        Journal.Ecrire("Cookies : purge confirmée. Tous les cookies du profil WebView2 ont été supprimés.");
    }

    public static bool DomaineSession(string domaine)
    {
        var hote = domaine.Trim().TrimStart('.');
        return hote.Equals("play.xbox.com", StringComparison.OrdinalIgnoreCase)
            || hote.EndsWith(".play.xbox.com", StringComparison.OrdinalIgnoreCase)
            || hote.Equals("xboxlive.com", StringComparison.OrdinalIgnoreCase)
            || hote.EndsWith(".xboxlive.com", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task EnregistrerArretAsync(CoreWebView2CookieManager gestionnaire)
    {
        try
        {
            var actuels = await LireAsync(gestionnaire);
            var marqueur = actuels.FirstOrDefault(c => c.Name.Equals(NomMarqueur, StringComparison.Ordinal))?.Valeur ?? "";
            EcrireReleve(actuels, marqueur);
            var persistants = actuels.Count(c => !c.Session);
            Journal.Ecrire($"Cookies : relevé d'arrêt écrit ({persistants} persistants, {actuels.Count - persistants} de session) dans {CheminReleve}.");
        }
        catch (Exception ex)
        {
            Journal.Erreur(ex, "Enregistrement des cookies à l'arrêt");
        }
    }

    private static string ExpirationLisible(CoreWebView2Cookie cookie)
    {
        if (cookie.IsSession)
            return "";
        try
        {
            return cookie.Expires.ToUniversalTime().ToString("o");
        }
        catch (ArgumentOutOfRangeException)
        {
            return "";
        }
    }

    private static bool Contient(List<EmpreinteCookie> actuels, EmpreinteCookie attendu)
    {
        return actuels.Any(c =>
            c.Name.Equals(attendu.Name, StringComparison.Ordinal) &&
            c.Domaine.Equals(attendu.Domaine, StringComparison.OrdinalIgnoreCase) &&
            c.Chemin.Equals(attendu.Chemin, StringComparison.Ordinal));
    }

    private static async Task<List<EmpreinteCookie>> LireAsync(CoreWebView2CookieManager gestionnaire)
    {
        IReadOnlyList<CoreWebView2Cookie> cookies = await gestionnaire.GetCookiesAsync("");
        var liste = new List<EmpreinteCookie>(cookies.Count);
        foreach (var cookie in cookies)
        {
            liste.Add(new EmpreinteCookie
            {
                Name = cookie.Name,
                Domaine = cookie.Domain,
                Chemin = cookie.Path,
                Session = cookie.IsSession,
                Expiration = ExpirationLisible(cookie),
                Valeur = cookie.Name.Equals(NomMarqueur, StringComparison.Ordinal) ? cookie.Value : ""
            });
        }

        return liste;
    }

    private static Releve? LireReleve()
    {
        if (!File.Exists(CheminReleve))
            return null;

        var json = File.ReadAllText(CheminReleve);
        return JsonSerializer.Deserialize<Releve>(json);
    }

    private static void EcrireReleve(List<EmpreinteCookie> cookies, string marqueur)
    {
        var dossier = Path.GetDirectoryName(CheminReleve);
        if (!string.IsNullOrEmpty(dossier))
            Directory.CreateDirectory(dossier);

        var releve = new Releve
        {
            Instant = DateTime.Now,
            Marqueur = marqueur,
            Cookies = cookies
        };
        var json = JsonSerializer.Serialize(releve, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(CheminReleve, json);
    }

    private sealed class Releve
    {
        public DateTime Instant { get; set; }
        public string Marqueur { get; set; } = "";
        public List<EmpreinteCookie> Cookies { get; set; } = new();
    }

    private sealed class EmpreinteCookie
    {
        public string Name { get; set; } = "";
        public string Domaine { get; set; } = "";
        public string Chemin { get; set; } = "";
        public bool Session { get; set; }
        public string Expiration { get; set; } = "";
        public string Valeur { get; set; } = "";
    }
}
