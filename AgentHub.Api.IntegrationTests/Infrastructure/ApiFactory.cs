using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

/// <summary>
/// Fabryka aplikacji testowej (<see cref="WebApplicationFactory{TEntryPoint}"/>) używana przez wszystkie testy integracyjne API.
/// Tworzy izolowany katalog tymczasowy z własną bazą SQLite, kluczami Data Protection oraz zaślepką <see cref="FakeEmailSender"/>,
/// a także wyłącza zadania w tle (<see cref="IHostedService"/>), aby testy HTTP były deterministyczne i niezależne od siebie.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "agenthub-tests-" + Guid.NewGuid());
    public FakeEmailSender Emails { get; } = new();
    public string WorkspacesRoot => Path.Combine(_dir, "workspaces");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_dir);
        Directory.CreateDirectory(WorkspacesRoot);

        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={Path.Combine(_dir, "test.db")}");
        builder.UseSetting("Workspaces:Root", WorkspacesRoot);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.RemoveAll<IEmailSender<AppUser>>();
            services.AddSingleton<IEmailSender<AppUser>>(Emails);
            services.AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(_dir, "keys")));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { Directory.Delete(_dir, true); } catch { /* sqlite file may still be locked */ }
    }
}