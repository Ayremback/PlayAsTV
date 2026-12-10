using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace XboxTVClient;

/// <summary>
/// Popup OAuth. Même CoreWebView2Environment que la fenêtre principale, donc les mêmes cookies.
/// </summary>
internal sealed class FenetreAuth : Form
{
    private const string UserAgentBureau =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36 Edg/140.0.0.0";

    private readonly CoreWebView2Environment _environnement;
    private readonly string _uri;
    private readonly string _flux;
    private readonly bool _agentBureau;
    private readonly Action<string, int> _fermee;
    private readonly Func<string, Form, Task> _ouvrirAutre;
    private readonly WebView2 _navigateur = new() { Dock = DockStyle.Fill, AllowExternalDrop = false };
    private int _termineeDeja;
    private int _dernierHttp;

    public CoreWebView2? Coeur => _navigateur.CoreWebView2;
    public int DernierHttp => _dernierHttp;

    public FenetreAuth(
        CoreWebView2Environment environnement,
        string uri,
        string flux,
        bool agentBureau,
        Form proprietaire,
        Action<string, int> fermee,
        Func<string, Form, Task> ouvrirAutre)
    {
        _environnement = environnement;
        _uri = uri;
        _flux = flux;
        _agentBureau = agentBureau;
        _fermee = fermee;
        _ouvrirAutre = ouvrirAutre;

        Text = "Connexion Xbox";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        Width = 520;
        Height = 780;
        MinimizeBox = true;
        MaximizeBox = true;
        ShowInTaskbar = true;
        TopMost = true;
        KeyPreview = true;
        Owner = proprietaire;
        Controls.Add(_navigateur);
    }

    public async Task InitialiserAsync()
    {
        try
        {
            await _navigateur.EnsureCoreWebView2Async(_environnement);
            var coeur = _navigateur.CoreWebView2
                ?? throw new InvalidOperationException("CoreWebView2 de la popup est introuvable.");

            // Même environnement que la fenêtre principale : les cookies de session sont partagés.
            // L'agent de bureau n'est posé que si le profil spoofe déjà l'UA (le Tizen casse souvent le formulaire).
            if (_agentBureau)
                coeur.Settings.UserAgent = UserAgentBureau;
            else
                Journal.Ecrire("Popup : aucun UA forcé (spoof désactivé).");
            coeur.Settings.IsStatusBarEnabled = false;
            coeur.Settings.AreDevToolsEnabled = false;
            coeur.Settings.IsScriptEnabled = true;

            JournalAuth.AttacherCadres(coeur, "popup");
            coeur.NavigationCompleted += async (_, e) =>
            {
                try
                {
                    _dernierHttp = e.HttpStatusCode;
                    Journal.Session("NAV popup HTTP " + e.HttpStatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + coeur.Source);
                    await JournalAuth.NavigationAsync("popup", coeur, e.HttpStatusCode);
                    if (!IsDisposed && e.IsSuccess && EstFlux(coeur.Source))
                        Terminer("page de flux chargée dans la popup");
                }
                catch (Exception ex)
                {
                    Journal.Erreur(ex, "Journal d'une navigation de popup");
                }
            };
            coeur.WindowCloseRequested += (_, _) => Terminer("window.close()");
            coeur.NewWindowRequested += (_, e) =>
            {
                try
                {
                    e.Handled = true;
                    if (string.IsNullOrWhiteSpace(e.Uri))
                        return;
                    _ = _ouvrirAutre(e.Uri, this);
                }
                catch (Exception ex)
                {
                    Journal.Erreur(ex, "Popup imbriquée");
                }
            };
            coeur.NavigationStarting += (_, e) =>
            {
                if (EstFlux(e.Uri))
                {
                    e.Cancel = true;
                    Terminer("retour au flux " + e.Uri);
                }
            };
            Journal.Ecrire("Popup d'authentification ouverte : " + _uri);
            if (!string.IsNullOrWhiteSpace(_uri))
                coeur.Navigate(_uri);
            Activate();
            _navigateur.Focus();
        }
        catch (Exception ex)
        {
            Journal.Erreur(ex, "Initialisation de la popup d'authentification");
            Terminer("échec d'initialisation");
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            Terminer("Échap");
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Terminer("fermeture de la fenêtre", fermer: false);
        base.OnFormClosed(e);
    }

    private void Terminer(string motif, bool fermer = true)
    {
        if (Interlocked.Exchange(ref _termineeDeja, 1) != 0)
            return;

        var url = _navigateur.CoreWebView2?.Source ?? _uri;
        Journal.Ecrire("Popup d'authentification fermée (" + motif + "). URL finale journalisée.");
        try
        {
            _fermee(url, _dernierHttp);
        }
        catch (Exception ex)
        {
            Journal.Erreur(ex, "Retour depuis la popup d'authentification");
        }

        if (!fermer || IsDisposed)
            return;

        BeginInvoke(() =>
        {
            if (!IsDisposed)
                Close();
        });
    }

    private bool EstFlux(string uriTexte)
    {
        if (!Uri.TryCreate(uriTexte, UriKind.Absolute, out var uri))
            return false;
        if (!Uri.TryCreate(_flux, UriKind.Absolute, out var flux))
            return false;
        return uri.Host.Equals(flux.Host, StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.StartsWith(flux.AbsolutePath, StringComparison.OrdinalIgnoreCase);
    }
}
