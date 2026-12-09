using Microsoft.AspNetCore.Identity;

/// <summary>
/// Zaślepka nadawcy wiadomości e-mail (<see cref="IEmailSender{AppUser}"/>) używana w testach integracyjnych.
/// Zamiast wysyłać prawdziwe e-maile przez SMTP, zapisuje linki potwierdzające oraz kody resetu hasła w pamięci kolekcji <see cref="Sent"/>.
/// </summary>
public class FakeEmailSender : IEmailSender<AppUser>
{
    public List<(string Email, string Kind, string Payload)> Sent { get; } = [];

    public Task SendConfirmationLinkAsync(AppUser user, string email, string confirmationLink)
    { Sent.Add((email, "confirm", confirmationLink)); return Task.CompletedTask; }

    public Task SendPasswordResetLinkAsync(AppUser user, string email, string resetLink)
    { Sent.Add((email, "reset-link", resetLink)); return Task.CompletedTask; }

    public Task SendPasswordResetCodeAsync(AppUser user, string email, string resetCode)
    { Sent.Add((email, "reset-code", resetCode)); return Task.CompletedTask; }
}