using System.Text.Json;
using CommerceFlow.Application.Identity;

namespace CommerceFlow.Infrastructure.Identity;

// A local mail simulation, outside both the repository and the web root.
// Contents are sensitive credentials, just like a password-reset email.
public sealed class DevelopmentPasswordResetDelivery : IPasswordResetDelivery
{
    public bool Available => true;
    public async Task DeliverAsync(string email, string token, DateTimeOffset expiresAtUtc, CancellationToken ct)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local)) throw new IOException("Local user profile unavailable.");
        var directory = Path.Combine(local, "CommerceFlow", "PasswordResetOutbox");
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
            Options = FileOptions.Asynchronous
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        await using var file = new FileStream(path, options);
        await JsonSerializer.SerializeAsync(file, new { Email = email, Token = token, ExpiresAtUtc = expiresAtUtc }, cancellationToken: ct);
    }
}
public sealed class UnconfiguredPasswordResetDelivery : IPasswordResetDelivery
{
    public bool Available => false;
    public Task DeliverAsync(string email, string token, DateTimeOffset expiresAtUtc, CancellationToken ct) =>
        throw new InvalidOperationException("Configure a password reset delivery adapter.");
}



