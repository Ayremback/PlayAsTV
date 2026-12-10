using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace XboxTVClient;

/// <summary>
/// Journal texte append-only. L'écriture disque est déportée sur un thread de fond :
/// WebResourceRequested est synchrone et bloquerait chaque requête du flux vidéo.
/// </summary>
internal static class Journal
{
    private const long TailleMaxOctets = 32L * 1024 * 1024;

    private static readonly ConcurrentQueue<string> Affichage = new();
    private readonly record struct Entree(string Bloc, bool Cible, bool AuthSeul, bool Session, bool Flux);

    private static readonly BlockingCollection<Entree> Attente = new();
    private static readonly Thread FilEcriture;

    private static FileStream _flux;
    private static StreamWriter _ecrivain;
    private static FileStream _fluxCibles;
    private static StreamWriter _ecrivainCibles;
    private static FileStream _fluxAuth;
    private static StreamWriter _ecrivainAuth;
    private static FileStream _fluxSession;
    private static StreamWriter _ecrivainSession;
    private static FileStream _fluxVideo;
    private static StreamWriter _ecrivainVideo;
    private static int _ferme;

    /// <summary>Chemin du fichier courant, sous %LOCALAPPDATA%\XboxTVClient.</summary>
    public static string Chemin { get; }

    /// <summary>Requêtes marquées AUTH et SAMSUNG, fichier séparé du journal général.</summary>
    public static string CheminCibles { get; }

    /// <summary>Navigations et textes des pages d'authentification.</summary>
    public static string CheminAuth { get; }

    /// <summary>Parcours lisible : actions, navigations, décisions. C'est ce fichier qui est relu après un signalement.</summary>
    public static string CheminSession { get; }

    /// <summary>Sondes vidéo du banc d'essai de flux.</summary>
    public static string CheminFlux { get; }

    /// <summary>Dossier de journal-flux.log. Le relevé par lancement y crée analyse\.</summary>
    public static string Dossier { get; }

    static Journal()
    {
        var dossier = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "XboxTVClient");
        Directory.CreateDirectory(dossier);
        Dossier = dossier;
        Chemin = Path.Combine(dossier, "journal-requetes.log");
        CheminCibles = Path.Combine(dossier, "journal-cibles.log");
        CheminAuth = Path.Combine(dossier, "journal-auth.log");
        CheminSession = Path.Combine(dossier, "session.log");
        CheminFlux = Path.Combine(dossier, "journal-flux.log");

        _flux = OuvrirFlux(Chemin);
        _ecrivain = CreerEcrivain(_flux);
        _fluxCibles = OuvrirFlux(CheminCibles);
        _ecrivainCibles = CreerEcrivain(_fluxCibles);
        _fluxAuth = OuvrirFlux(CheminAuth);
        _ecrivainAuth = CreerEcrivain(_fluxAuth);
        _fluxSession = OuvrirFlux(CheminSession);
        _ecrivainSession = CreerEcrivain(_fluxSession);
        _fluxVideo = OuvrirFlux(CheminFlux);
        _ecrivainVideo = CreerEcrivain(_fluxVideo);

        FilEcriture = new Thread(EcrireEnContinu)
        {
            IsBackground = true,
            Name = "Journal XboxTV"
        };
        FilEcriture.Start();
    }

    public static void Ecrire(string message)
    {
        Ajouter(message, cible: false);
    }

    /// <summary>Ligne marquée, écrite dans le journal général et dans journal-cibles.log.</summary>
    public static void Marquer(string marque, string message)
    {
        Ajouter("[" + marque + "] " + message, cible: true);
    }

    /// <summary>Uniquement journal-auth.log. Le texte long n'entre pas dans le panneau.</summary>
    public static void Auth(string message)
    {
        var bloc = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {SecuriteJournal.Nettoyer(message)}";
        try
        {
            Attente.Add(new Entree(bloc, false, true, false, false));
        }
        catch (InvalidOperationException ex)
        {
            Debug.WriteLine(ex);
        }
    }

    private static void Ajouter(string message, bool cible)
    {
        var bloc = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {SecuriteJournal.Nettoyer(message)}";

        try
        {
            Attente.Add(new Entree(bloc, cible, false, false, false));
        }
        catch (InvalidOperationException ex)
        {
            // CompleteAdding a déjà été appelé pendant la fermeture.
            Debug.WriteLine(ex);
        }

        Affichage.Enqueue(bloc);
        var surplus = Affichage.Count - 3000;
        for (var i = 0; i < surplus; i++)
            Affichage.TryDequeue(out _);
    }

    /// <summary>Ligne courte du parcours, uniquement dans session.log.</summary>
    public static void Session(string message)
    {
        var bloc = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {SecuriteJournal.Nettoyer(message)}";
        try
        {
            Attente.Add(new Entree(bloc, false, false, true, false));
        }
        catch (InvalidOperationException ex)
        {
            Debug.WriteLine(ex);
        }
    }

    /// <summary>Sonde et verdict du banc de flux, uniquement dans journal-flux.log.</summary>
    public static void Flux(string message)
    {
        var bloc = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {SecuriteJournal.Nettoyer(message)}";
        try
        {
            Attente.Add(new Entree(bloc, false, false, false, true));
        }
        catch (InvalidOperationException ex)
        {
            Debug.WriteLine(ex);
        }
    }

    public static void Erreur(Exception ex, string contexte)
    {
        var message = $"ERREUR {contexte}{Environment.NewLine}{ex}";
        Ecrire(message);
        Session(message);
    }

    /// <summary>Lignes pas encore affichées dans le panneau. Appelé depuis le thread UI.</summary>
    public static List<string> RecupererAffichage()
    {
        var lignes = new List<string>();
        while (Affichage.TryDequeue(out var ligne))
            lignes.Add(ligne);
        return lignes;
    }

    public static void Fermer()
    {
        if (Interlocked.Exchange(ref _ferme, 1) != 0)
            return;

        Attente.CompleteAdding();
        if (!FilEcriture.Join(TimeSpan.FromSeconds(3)))
        {
            Signaler(new TimeoutException("Le thread du journal ne s'est pas arrêté à temps."));
            return;
        }

        try
        {
            _ecrivain.Dispose();
            _ecrivainCibles.Dispose();
            _ecrivainAuth.Dispose();
            _ecrivainSession.Dispose();
            _ecrivainVideo.Dispose();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    private static void EcrireEnContinu()
    {
        try
        {
            foreach (var entree in Attente.GetConsumingEnumerable())
            {
                try
                {
                    if (entree.AuthSeul)
                    {
                        _ecrivainAuth.WriteLine(entree.Bloc);
                        _ecrivainAuth.WriteLine();
                        _ecrivainAuth.Flush();
                        if (_fluxAuth.Length >= TailleMaxOctets)
                            TournerAuth();
                        continue;
                    }

                    if (entree.Session)
                    {
                        _ecrivainSession.WriteLine(entree.Bloc);
                        _ecrivainSession.Flush();
                        if (_fluxSession.Length >= TailleMaxOctets)
                            TournerSession();
                        continue;
                    }

                    if (entree.Flux)
                    {
                        _ecrivainVideo.WriteLine(entree.Bloc);
                        _ecrivainVideo.Flush();
                        if (_fluxVideo.Length >= TailleMaxOctets)
                            TournerFlux();
                        continue;
                    }

                    _ecrivain.WriteLine(entree.Bloc);
                    _ecrivain.WriteLine();
                    _ecrivain.Flush();
                    if (entree.Cible)
                    {
                        _ecrivainCibles.WriteLine(entree.Bloc);
                        _ecrivainCibles.WriteLine();
                        _ecrivainCibles.Flush();
                        if (_fluxCibles.Length >= TailleMaxOctets)
                            TournerCibles();
                    }

                    if (_flux.Length >= TailleMaxOctets)
                        Tourner();
                }
                catch (Exception ex)
                {
                    Signaler(ex);
                    RouvrirApresEchec();
                }
            }
        }
        catch (Exception ex)
        {
            Signaler(ex);
        }
    }

    /// <summary>
    /// Un flux jeu génère énormément de requêtes. On ne garde que le fichier courant
    /// et une archive, pour ne pas remplir le disque.
    /// </summary>
    private static void Tourner()
    {
        try
        {
            _ecrivain.Flush();
            _ecrivain.Dispose();

            var dossier = Path.GetDirectoryName(Chemin)
                ?? throw new InvalidOperationException("Dossier du journal introuvable.");
            var archive = Path.Combine(dossier, "journal-requetes.1.log");
            if (File.Exists(archive))
                File.Delete(archive);
            if (File.Exists(Chemin))
                File.Move(Chemin, archive);
        }
        catch (Exception ex)
        {
            Signaler(ex);
        }
        finally
        {
            RouvrirApresEchec();
        }
    }

    private static void TournerCibles()
    {
        try
        {
            _ecrivainCibles.Flush();
            _ecrivainCibles.Dispose();

            var dossier = Path.GetDirectoryName(CheminCibles)
                ?? throw new InvalidOperationException("Dossier du journal des cibles introuvable.");
            var archive = Path.Combine(dossier, "journal-cibles.1.log");
            if (File.Exists(archive))
                File.Delete(archive);
            if (File.Exists(CheminCibles))
                File.Move(CheminCibles, archive);
        }
        catch (Exception ex)
        {
            Signaler(ex);
        }
        finally
        {
            try
            {
                _fluxCibles = OuvrirFlux(CheminCibles);
                _ecrivainCibles = CreerEcrivain(_fluxCibles);
            }
            catch (Exception ex)
            {
                Signaler(ex);
            }
        }
    }

    private static void TournerAuth()
    {
        try
        {
            _ecrivainAuth.Flush();
            _ecrivainAuth.Dispose();

            var dossier = Path.GetDirectoryName(CheminAuth)
                ?? throw new InvalidOperationException("Dossier du journal d'authentification introuvable.");
            var archive = Path.Combine(dossier, "journal-auth.1.log");
            if (File.Exists(archive))
                File.Delete(archive);
            if (File.Exists(CheminAuth))
                File.Move(CheminAuth, archive);
        }
        catch (Exception ex)
        {
            Signaler(ex);
        }
        finally
        {
            try
            {
                _fluxAuth = OuvrirFlux(CheminAuth);
                _ecrivainAuth = CreerEcrivain(_fluxAuth);
            }
            catch (Exception ex)
            {
                Signaler(ex);
            }
        }
    }

    private static void TournerSession()
    {
        try
        {
            _ecrivainSession.Flush();
            _ecrivainSession.Dispose();

            var dossier = Path.GetDirectoryName(CheminSession)
                ?? throw new InvalidOperationException("Dossier du journal de session introuvable.");
            var archive = Path.Combine(dossier, "session.1.log");
            if (File.Exists(archive))
                File.Delete(archive);
            if (File.Exists(CheminSession))
                File.Move(CheminSession, archive);
        }
        catch (Exception ex)
        {
            Signaler(ex);
        }
        finally
        {
            try
            {
                _fluxSession = OuvrirFlux(CheminSession);
                _ecrivainSession = CreerEcrivain(_fluxSession);
            }
            catch (Exception ex)
            {
                Signaler(ex);
            }
        }
    }

    private static void TournerFlux()
    {
        try
        {
            _ecrivainVideo.Flush();
            _ecrivainVideo.Dispose();

            var dossier = Path.GetDirectoryName(CheminFlux)
                ?? throw new InvalidOperationException("Dossier du journal de flux introuvable.");
            var archive = Path.Combine(dossier, "journal-flux.1.log");
            if (File.Exists(archive))
                File.Delete(archive);
            if (File.Exists(CheminFlux))
                File.Move(CheminFlux, archive);
        }
        catch (Exception ex)
        {
            Signaler(ex);
        }
        finally
        {
            try
            {
                _fluxVideo = OuvrirFlux(CheminFlux);
                _ecrivainVideo = CreerEcrivain(_fluxVideo);
            }
            catch (Exception ex)
            {
                Signaler(ex);
            }
        }
    }

    private static void RouvrirApresEchec()
    {
        try
        {
            _flux = OuvrirFlux(Chemin);
            _ecrivain = CreerEcrivain(_flux);
        }
        catch (Exception ex)
        {
            Signaler(ex);
        }
    }

    private static FileStream OuvrirFlux(string chemin)
    {
        return new FileStream(chemin, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
    }

    private static StreamWriter CreerEcrivain(Stream flux)
    {
        // BOM : le Bloc-notes Windows reconnaît alors l'UTF-8 sans deviner l'encodage.
        return new StreamWriter(flux, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true))
        {
            AutoFlush = false
        };
    }

    private static void Signaler(Exception ex)
    {
        Debug.WriteLine(ex);
        try
        {
            var secours = Path.Combine(Path.GetTempPath(), "XboxTVClient-erreur-journal.txt");
            File.AppendAllText(secours, ex + Environment.NewLine);
        }
        catch (Exception secoursEx)
        {
            Debug.WriteLine(secoursEx);
        }

        Affichage.Enqueue($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] ERREUR écriture du journal : {ex.Message}");
    }
}
