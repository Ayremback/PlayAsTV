namespace XboxTVClient;

/// <summary>
/// Point d'entrée. Toutes les exceptions qui échappent à l'interface sont écrites dans le journal.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        Application.ThreadException += (_, e) =>
            Journal.Erreur(e.Exception, "Exception sur le thread de l'interface");

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                Journal.Erreur(ex, "Exception non gérée");
            else
                Journal.Ecrire("ERREUR exception non gérée : " + e.ExceptionObject);
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Journal.Erreur(e.Exception, "Exception de tâche non observée");
            e.SetObserved();
        };

        try
        {
            var configuration = ConfigurationClient.Charger(Environment.GetCommandLineArgs());
            Application.Run(new MainForm(configuration));
        }
        catch (ConfigurationInvalideException ex)
        {
            MessageBox.Show(
                ex.Message,
                "Xbox TV — configuration",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            Environment.ExitCode = 1;
        }
        catch (Exception ex)
        {
            try
            {
                Journal.Erreur(ex, "Arrêt inattendu");
            }
            catch (Exception journalEx)
            {
                System.Diagnostics.Debug.WriteLine(journalEx);
            }

            MessageBox.Show(
                ex.Message,
                "Xbox TV",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
