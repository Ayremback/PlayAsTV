using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace PlayAsTV;

/// <summary>
/// Vérifie qu'une navigation vers le flux produit vraiment une vidéo en lecture.
/// Le minuteur dure 90 s. Un readyState d'au moins 3 compte comme un démarrage.
/// </summary>
internal sealed class FluxDiagnostic : IDisposable
{
    private const int DureeSecondes = 90;

    private readonly System.Windows.Forms.Timer _sondage = new() { Interval = 2000 };
    private CoreWebView2? _coeur;
    private DateTime _echeanceUtc;
    private bool _actif;
    private bool _lectureAtteinte;
    private bool _sondageEnCours;
    private int _dernierHttp;
    private Func<string, bool>? _estFiche;

    public event Action<string>? Verdict;

    public FluxDiagnostic()
    {
        _sondage.Tick += (_, _) => _ = SonderAsync();
    }

    public void Attacher(CoreWebView2 coeur)
    {
        _coeur = coeur;
    }

    public void ReconnaitreFiche(Func<string, bool> estFiche)
    {
        _estFiche = estFiche;
    }

    public void NoterHttp(int http)
    {
        _dernierHttp = http;
    }

    /// <summary>Relance l'observation à chaque navigation vers stream_url.</summary>
    public void Demarrer()
    {
        _actif = true;
        _lectureAtteinte = false;
        _echeanceUtc = DateTime.UtcNow.AddSeconds(DureeSecondes);
        _sondage.Start();
        Journal.Flux("Timer started: " + DureeSecondes.ToString(CultureInfo.InvariantCulture) + " s.");
        Verdict?.Invoke(
            "Video stream: waiting — no HTML5 playback yet ("
            + DureeSecondes.ToString(CultureInfo.InvariantCulture) + "s probe)");
    }

    public void Dispose()
    {
        _sondage.Stop();
        _sondage.Dispose();
    }

    private async Task SonderAsync()
    {
        if (!_actif || _sondageEnCours || _coeur is null)
            return;

        _sondageEnCours = true;
        try
        {
            var releve = await LireVideosAsync(_coeur);
            Journal.Flux("vidéos=" + releve.Nombre.ToString(CultureInfo.InvariantCulture)
                + " readyState=" + (releve.Etats.Count == 0 ? "(aucune)" : string.Join(",", releve.Etats)));

            if (releve.Etats.Any(etat => etat >= 3))
            {
                _lectureAtteinte = true;
                _actif = false;
                _sondage.Stop();
                Journal.Flux("Playback reached: a video has readyState >= 3.");
                Verdict?.Invoke("Video stream: playing — <video> element with readyState ≥ 3");
                return;
            }

            if (await ReleverBlocageFormuleAsync(_coeur))
                return;

            if (await ReleverErreurFluxAsync(_coeur))
                return;

            if (DateTime.UtcNow < _echeanceUtc)
                return;

            _actif = false;
            _sondage.Stop();
            if (_lectureAtteinte)
                return;

            var texte = await PageWeb.TexteAsync(_coeur.ExecuteScriptAsync, 2000);
            var sb = new StringBuilder();
            sb.AppendLine("STREAM FAIL: no video reached readyState >= 3 within 90 s.");
            sb.Append("URL: ").AppendLine(_coeur.Source);
            sb.Append("HTTP: ").AppendLine(_dernierHttp.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("Visible text:");
            sb.Append(texte.Length <= 2000 ? texte : texte[..2000]);
            Journal.Flux(sb.ToString().TrimEnd());
            Verdict?.Invoke("Video stream: failed — no video readyState ≥ 3 within 90s");
        }
        catch (Exception ex)
        {
            Journal.Erreur(ex, "Sonde du flux vidéo");
        }
        finally
        {
            _sondageEnCours = false;
        }
    }

    private static async Task<ReleveVideos> LireVideosAsync(CoreWebView2 coeur)
    {
        const string script = """
            (function () {
              var videos = document.querySelectorAll("video");
              var etats = [];
              for (var i = 0; i < videos.length; i++) etats.push(videos[i].readyState);
              return { nombre: videos.length, etats: etats };
            })()
            """;

        var json = await coeur.ExecuteScriptAsync(script);
        if (string.IsNullOrWhiteSpace(json) || json == "null")
            return new ReleveVideos(0, []);

        using var document = JsonDocument.Parse(json);
        var racine = document.RootElement;
        var nombre = racine.TryGetProperty("nombre", out var nombreJson) && nombreJson.TryGetInt32(out var n) ? n : 0;
        var etats = new List<int>();
        if (racine.TryGetProperty("etats", out var etatsJson) && etatsJson.ValueKind == JsonValueKind.Array)
        {
            foreach (var etat in etatsJson.EnumerateArray())
            {
                if (etat.TryGetInt32(out var valeur))
                    etats.Add(valeur);
            }
        }

        return new ReleveVideos(nombre, etats);
    }

    /// <summary>
    /// Mur d'abonnement. Le verdict reste « blocage formule », distinct de « échec ».
    /// </summary>
    private async Task<bool> ReleverBlocageFormuleAsync(CoreWebView2 coeur)
    {
        var texte = await PageWeb.TexteAsync(coeur.ExecuteScriptAsync, 8000);
        if (_estFiche?.Invoke(coeur.Source) == true && await ABoutonLancementAsync(coeur))
            return false;
        if (!ContientMurAbonnement(texte))
            return false;

        var extrait = texte.Length <= 500 ? texte : texte[..500];
        Journal.Flux("[BLOCAGE] " + extrait);
        _actif = false;
        _sondage.Stop();
        Journal.Flux("Verdict: subscription wall");
        Verdict?.Invoke("Video stream: subscription wall — upgrade / subscribe text on screen");
        return true;
    }

    /// <summary>
    /// Erreur déjà affichée par la page. Le verdict « erreur de flux » reste distinct de « échec » et de « blocage formule ».
    /// </summary>
    private async Task<bool> ReleverErreurFluxAsync(CoreWebView2 coeur)
    {
        var texte = await PageWeb.TexteAsync(coeur.ExecuteScriptAsync, 8000);
        if (!ContientErreurFlux(texte))
            return false;

        var extrait = texte.Length <= 500 ? texte : texte[..500];
        Journal.Flux("[ERREUR] " + extrait + Environment.NewLine + "URL: " + coeur.Source);
        _actif = false;
        _sondage.Stop();
        Journal.Flux("Verdict: page error");
        Verdict?.Invoke("Video stream: page error — visible failure text (error / incompatible / impossible…)");
        return true;
    }

    private static bool ContientErreurFlux(string texte)
    {
        string[] mots = ["erreur", "error", "impossible", "pas compatible", "réessayer"];
        foreach (var mot in mots)
        {
            if (texte.Contains(mot, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool ContientMurAbonnement(string texte)
    {
        string[] mots = ["mise à niveau", "passez à", "abonnez-vous", "abonnement requis"];
        foreach (var mot in mots)
        {
            if (texte.Contains(mot, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>Une fiche avec un bouton Jouer / Play n'est pas un mur d'abonnement.</summary>
    private static async Task<bool> ABoutonLancementAsync(CoreWebView2 coeur)
    {
        const string script = """
            (function () {
              function lancement(texte) {
                if (texte === "jouer" || texte === "play" || texte === "lancer" || texte === "diffuser" || texte === "stream")
                  return true;
                if (texte.indexOf("jouer") === 0 || texte.indexOf("play") === 0 || texte.indexOf("lancer") === 0)
                  return true;
                var cloud = texte.indexOf("cloud") !== -1;
                return cloud && (texte.indexOf("jouer") !== -1 || texte.indexOf("play") !== -1 || texte.indexOf("stream") !== -1);
              }
              var noeuds = document.querySelectorAll("button, a, [role='button']");
              for (var i = 0; i < noeuds.length; i++) {
                var texte = (noeuds[i].innerText || "").replace(/\s+/g, " ").trim().toLowerCase();
                if (texte.length === 0 || texte.length > 80) continue;
                if (lancement(texte)) return true;
              }
              return false;
            })()
            """;

        var json = await coeur.ExecuteScriptAsync(script);
        return string.Equals(json, "true", StringComparison.Ordinal);
    }

    private readonly record struct ReleveVideos(int Nombre, List<int> Etats);
}
