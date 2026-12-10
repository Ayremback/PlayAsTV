using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace XboxTVClient;

/// <summary>Écrit le parcours d'authentification dans journal-auth.log, sans secret.</summary>
internal static class JournalAuth
{
    public static async Task<string> NavigationAsync(string origine, CoreWebView2 coeur, int http)
    {
        var texte = await PageWeb.TexteAsync(coeur.ExecuteScriptAsync, 4000);
        EcrireNavigation(origine, coeur.Source, http, texte);
        SecuriteJournal.PublierSignaux(coeur.Source, texte);
        return "";
    }

    public static async Task<string> NavigationCadreAsync(string origine, CoreWebView2Frame cadre, int http)
    {
        var url = await PageWeb.EvaluerAsync(cadre.ExecuteScriptAsync, "location.href");
        var texte = await PageWeb.TexteAsync(cadre.ExecuteScriptAsync, 4000);
        EcrireNavigation(origine, url, http, texte);
        SecuriteJournal.PublierSignaux(url, texte);
        return "";
    }

    public static void AttacherCadres(CoreWebView2 coeur, string origine)
    {
        coeur.FrameCreated += (_, e) => AttacherCadre(e.Frame, origine);
    }

    private static void AttacherCadre(CoreWebView2Frame cadre, string origine)
    {
        cadre.FrameCreated += (_, e) => AttacherCadre(e.Frame, origine);
        cadre.NavigationCompleted += async (_, e) =>
        {
            try
            {
                await NavigationCadreAsync(origine + " cadre", cadre, e.HttpStatusCode);
            }
            catch (Exception ex)
            {
                Journal.Erreur(ex, "Journal d'un cadre " + origine);
            }
        };
    }

    public static void Capture(string origine, string url, int http, string texte)
    {
        var sb = new StringBuilder();
        sb.Append("CAPTURE ").AppendLine(origine);
        sb.Append("URL: ").AppendLine(url);
        sb.Append("HTTP: ").AppendLine(http.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("Texte visible:");
        sb.Append(Tronquer(texte, 4000));
        Journal.Auth(sb.ToString().TrimEnd());
        SecuriteJournal.PublierSignaux(url, texte);
    }

    public static void Document(string url, int http)
    {
        SecuriteJournal.PublierSignaux(url, null);
        Journal.Auth(
            "DOCUMENT" + Environment.NewLine +
            "URL: " + url + Environment.NewLine +
            "HTTP: " + http.ToString(CultureInfo.InvariantCulture));
    }

    private static void EcrireNavigation(string origine, string url, int http, string texte)
    {
        var sb = new StringBuilder();
        sb.Append("NAVIGATION ").AppendLine(origine);
        sb.Append("URL: ").AppendLine(url);
        sb.Append("HTTP: ").AppendLine(http.ToString(CultureInfo.InvariantCulture));
        sb.AppendLine("Texte visible:");
        sb.Append(Tronquer(texte, 4000));
        Journal.Auth(sb.ToString().TrimEnd());
    }

    private static string Tronquer(string texte, int max)
    {
        if (texte.Length <= max)
            return texte;
        return texte[..max];
    }
}

internal static class PageWeb
{
    public static async Task<string> TexteAsync(Func<string, Task<string>> executer, int max)
    {
        var script = "(function(){var t=document.body&&document.body.innerText?document.body.innerText:'';if(t.length>"
            + max.ToString(CultureInfo.InvariantCulture)
            + ")t=t.slice(0,"
            + max.ToString(CultureInfo.InvariantCulture)
            + ");return t;})()";
        return await EvaluerAsync(executer, script);
    }

    public static async Task<string> EvaluerAsync(Func<string, Task<string>> executer, string script)
    {
        var json = await executer(script);
        if (string.IsNullOrWhiteSpace(json) || json == "null")
            return "";
        var texte = JsonSerializer.Deserialize<string>(json) ?? "";
        return texte;
    }
}
