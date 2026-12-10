using System.Text.RegularExpressions;

namespace XboxTVClient;

/// <summary>
/// Retire les identifiants et les mots de passe avant toute écriture de journal.
/// Les noms de cookies et les codes d'erreur (error, AADSTS) restent lisibles.
/// </summary>
internal static partial class SecuriteJournal
{
    public static string Nettoyer(string? texte)
    {
        if (string.IsNullOrEmpty(texte))
            return texte ?? "";

        var sansParametre = ParametreSensible().Replace(texte, "$1$2=(omis)");
        var sansCookie = LigneCookie().Replace(sansParametre, evaluateur =>
            evaluateur.Groups[1].Value + NomsSeuls(evaluateur.Groups[2].Value));
        var sansAutorisation = LigneAutorisation().Replace(sansCookie, "$1(omis)");
        return Courriel().Replace(sansAutorisation, "(identifiant omis)");
    }

    /// <summary>Ligne de journal : nom, domaine et chemin, jamais la valeur.</summary>
    public static string DecrireCookiePose(string enteteSetCookie, string url)
    {
        var nom = NomPrincipal(enteteSetCookie);
        var domaine = Attribut(enteteSetCookie, "domain");
        var chemin = Attribut(enteteSetCookie, "path");
        if (domaine.Length == 0 && Uri.TryCreate(url, UriKind.Absolute, out var uri))
            domaine = uri.IdnHost;
        if (chemin.Length == 0)
            chemin = "/";
        return "Cookie posé : " + nom + " ; domaine=" + domaine + " ; chemin=" + chemin;
    }

    public static event Action<string>? Signaux;

    public static void PublierSignaux(string? url, string? corps)
    {
        var signaux = ExtraireSignaux(url, corps);
        if (signaux.Length == 0)
            return;
        Signaux?.Invoke(signaux);
    }

    public static string ExtraireSignaux(string? url, string? corps)
    {
        var vus = new List<string>();
        AjouterParametres(url, vus);
        AjouterParametres(corps, vus);
        AjouterAadsts(url, vus);
        AjouterAadsts(corps, vus);
        return vus.Count == 0 ? "" : string.Join(Environment.NewLine, vus);
    }

    private static void AjouterParametres(string? texte, List<string> vus)
    {
        if (string.IsNullOrEmpty(texte))
            return;

        foreach (Match correspondance in ParametreErreur().Matches(texte))
        {
            var cle = correspondance.Groups[1].Value;
            var brut = correspondance.Groups[2].Value;
            string valeur;
            try
            {
                valeur = Uri.UnescapeDataString(brut.Replace("+", " "));
            }
            catch (UriFormatException)
            {
                valeur = brut;
            }

            var ligne = cle + " = " + Nettoyer(valeur);
            if (!vus.Contains(ligne))
                vus.Add(ligne);
        }
    }

    private static void AjouterAadsts(string? texte, List<string> vus)
    {
        if (string.IsNullOrEmpty(texte))
            return;

        foreach (Match correspondance in CodeAadsts().Matches(texte))
        {
            var code = correspondance.Value.ToUpperInvariant();
            if (!vus.Contains(code))
                vus.Add(code);
        }
    }

    private static string NomsSeuls(string valeur)
    {
        var noms = new List<string>();
        foreach (var morceau in valeur.Split(';'))
        {
            var nom = NomPrincipal(morceau);
            if (nom.Length == 0 || EstAttribut(nom))
                continue;
            if (!noms.Contains(nom))
                noms.Add(nom);
        }

        return noms.Count == 0 ? "(sans nom)" : string.Join("; ", noms);
    }

    private static string NomPrincipal(string morceau)
    {
        var part = morceau.Trim();
        if (part.Length == 0)
            return "";
        var egal = part.IndexOf('=');
        return (egal < 0 ? part : part[..egal]).Trim();
    }

    private static string Attribut(string entete, string nom)
    {
        foreach (var morceau in entete.Split(';'))
        {
            var part = morceau.Trim();
            var egal = part.IndexOf('=');
            if (egal <= 0)
                continue;
            if (!part[..egal].Trim().Equals(nom, StringComparison.OrdinalIgnoreCase))
                continue;
            return part[(egal + 1)..].Trim();
        }

        return "";
    }

    private static bool EstAttribut(string nom)
    {
        return nom.Equals("path", StringComparison.OrdinalIgnoreCase)
            || nom.Equals("domain", StringComparison.OrdinalIgnoreCase)
            || nom.Equals("expires", StringComparison.OrdinalIgnoreCase)
            || nom.Equals("max-age", StringComparison.OrdinalIgnoreCase)
            || nom.Equals("samesite", StringComparison.OrdinalIgnoreCase)
            || nom.Equals("secure", StringComparison.OrdinalIgnoreCase)
            || nom.Equals("httponly", StringComparison.OrdinalIgnoreCase)
            || nom.Equals("priority", StringComparison.OrdinalIgnoreCase)
            || nom.Equals("partitioned", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"(?i)([?&#])(password|passwd|pwd|username|user_name|login|email|login_hint)=([^&#\s]*)", RegexOptions.CultureInvariant)]
    private static partial Regex ParametreSensible();

    [GeneratedRegex(@"(?i)\b(error|error_description|error_code)=([^&#\s]+)", RegexOptions.CultureInvariant)]
    private static partial Regex ParametreErreur();

    [GeneratedRegex(@"AADSTS\d{3,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CodeAadsts();

    [GeneratedRegex(@"(?im)^([ \t]*(?:Cookie|Set-Cookie)\s*:\s*)(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex LigneCookie();

    [GeneratedRegex(@"(?im)^([ \t]*Authorization\s*:\s*).+$", RegexOptions.CultureInvariant)]
    private static partial Regex LigneAutorisation();

    [GeneratedRegex(@"\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Courriel();
}
