using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using TaskFlow.Desktop.Forms;
using TaskFlow.Desktop.Session;
using TaskFlow.Infrastructure.AI;
using TaskFlow.Infrastructure.DependencyInjection;
using TaskFlow.Infrastructure.Persistence;
// TaskFlow.Application ad alanıyla çakışmaması için WinForms Application sınıfına takma ad.
using WinFormsApplication = System.Windows.Forms.Application;

namespace TaskFlow.Desktop;

internal static class Program
{
    private const string Caption = "TaskFlow";

    [STAThread]
    private static int Main()
    {
        ApplicationConfiguration.Initialize();

        // Arayüz yalnızca Türkçedir: tarih, gün/ay adları (ör. takvim) ve sayı biçimleri tr-TR ile gösterilir.
        // Yalnızca biçimlendirme kültürü ayarlanır; kalıcı veriler kültürden bağımsız (Invariant/UTC) işlenir.
        var culture = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
        System.Globalization.CultureInfo.CurrentCulture = culture;

        DesktopTheme.Apply();

        // Beklenmeyen hatalar gizlenmez: kullanıcıya ayrıntısız, anlaşılır bir mesajla gösterilir.
        WinFormsApplication.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        WinFormsApplication.ThreadException += (_, _) => ShowError(
            "Beklenmeyen bir hata oluştu. İşlem tamamlanamadı; sorun sürerse uygulamayı yeniden başlatın.");

        // Konum TaskFlowDatabasePath'ten gelir: LocalApplicationData/TaskFlow/taskflow.db veya TASKFLOW_DB_PATH.
        var pathResult = TaskFlowDatabaseInitializer.TryResolveConnectionString(out var connectionString);
        if (!pathResult.IsSuccess || connectionString is null)
        {
            ShowError(pathResult.ErrorMessage!);
            return 1;
        }

        var services = new ServiceCollection()
            .AddTaskFlow(connectionString, GeminiOptions.FromEnvironment());
        services.AddSingleton<CurrentUserSession>();

        using var serviceProvider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });

        DatabaseInitializationResult initResult;
        try
        {
            // Mesaj döngüsü başlamadan, senkronizasyon bağlamı yokken beklemek güvenlidir.
            initResult = TaskFlowDatabaseInitializer.InitializeAsync(serviceProvider).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            ShowError("Veritabanı başlatılırken beklenmeyen bir hata oluştu. Lütfen uygulamayı yeniden başlatın.");
            return 1;
        }

        if (!initResult.IsSuccess)
        {
            ShowError($"{initResult.ErrorMessage}{Environment.NewLine}{Environment.NewLine}Konum: {DataSourceOf(connectionString)}");
            return 1;
        }

        // Oturum yalnızca bellekte tutulur ve uygulama nasıl kapanırsa kapansın temizlenir.
        var session = serviceProvider.GetRequiredService<CurrentUserSession>();
        try
        {
            RunSessionLoop(serviceProvider, session);
            return 0;
        }
        finally
        {
            session.SignOut();
        }
    }

    /// <summary>
    /// Giriş → ana pencere döngüsü. "Çıkış Yap" oturumu temizleyip giriş ekranına döner; giriş ekranı veya ana
    /// pencere başka şekilde kapatılırsa uygulama sonlanır. Formlar kök sağlayıcıda izlenmesinler diye
    /// ActivatorUtilities ile oluşturulur ve her turda dispose edilir.
    /// </summary>
    private static void RunSessionLoop(IServiceProvider services, CurrentUserSession session)
    {
        while (true)
        {
            using (var loginForm = ActivatorUtilities.CreateInstance<LoginForm>(services))
            {
                // Oturum açılmadıysa MainForm hiç oluşturulmaz.
                if (loginForm.ShowDialog() != DialogResult.OK || !session.IsAuthenticated)
                {
                    return;
                }
            }

            bool signOutRequested;
            using (var mainForm = ActivatorUtilities.CreateInstance<MainForm>(services))
            {
                WinFormsApplication.Run(mainForm);
                signOutRequested = mainForm.SignOutRequested;
            }

            session.SignOut();
            if (!signOutRequested)
            {
                return;
            }
        }
    }

    private static string DataSourceOf(string connectionString) =>
        new SqliteConnectionStringBuilder(connectionString).DataSource;

    private static void ShowError(string message) =>
        MessageBox.Show(message, Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
}
