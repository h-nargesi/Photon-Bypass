using PhotonBypass.Domain.OutSource.Model;

namespace PhotonBypass.Domain.OutSource;

public interface IEmailService
{
    Task SendResetPasswordLink(string fullname, string email, string hash_code);

    Task SendConnectionEmail(string fullname, string email, ConnectionEmailContext context);

    Task FinishServiceAlert(string fullname, string username, string email, string type, string left);

    /// <summary>Docs/50 D13: a queued grant of the account started — the email twin of the social notice.</summary>
    Task NextGrantStarted(string fullname, string username, string email, string plan_title);

    Task SendWelcomeEmail(string fullname, string email, string username);

    Task SendRenewalSuccessEmail(string fullname, string email, string plan_title, int price, string expiration);

    /// <summary>Receipt rejected by the admin (Docs/15 review phase, D9) — the email twin of the social notice.</summary>
    Task SendReceiptRejected(string fullname, string email, ReceiptRejectedNotice notice);
}
