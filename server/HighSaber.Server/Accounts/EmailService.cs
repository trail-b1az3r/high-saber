using System.Net.Http.Headers;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using HighSaber.Server.Data;

namespace HighSaber.Server.Accounts;

/// <summary>How this server sends mail, through Cloudflare. Without these, nothing about email is shown anywhere.</summary>
public sealed class MailOptions
{
    /// <summary>The Cloudflare account and an API token that may send email.</summary>
    public string Account { get; set; } = "";
    public string Token { get; set; } = "";
    /// <summary>The sender, such as "no-reply@example.com", at a domain that is set up for sending there.</summary>
    public string From { get; set; } = "";
    /// <summary>More than this many in a day are not sent, so that nobody can run up a bill.</summary>
    public int PerDay { get; set; } = 200;
}

public interface IMailer
{
    bool Ready { get; }
    Task SendAsync(string to, string subject, string text);
}

public sealed class CloudflareMailer(IHttpClientFactory clients, MailOptions options) : IMailer
{
    public bool Ready => options.Account.Length > 0 && options.Token.Length > 0 && options.From.Length > 0;

    public async Task SendAsync(string to, string subject, string text)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.cloudflare.com/client/v4/accounts/{Uri.EscapeDataString(options.Account)}/email/sending/send")
        {
            Content = JsonContent.Create(new { to, from = new { address = options.From, name = "HighSaber" }, subject, text })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Token);
        using var client = clients.CreateClient("accounts");
        using var answer = await client.SendAsync(request);
        // The answer could name the address, which doesn't belong into the log
        if (!answer.IsSuccessStatusCode) throw new HttpRequestException($"Cloudflare answered {(int)answer.StatusCode} to a mail.");
    }
}

/// <summary>Players' own email addresses: they confirm one with a link, and can then sign in with it and choose a new password when they forgot theirs.</summary>
public sealed class EmailService(Store store, PasswordService passwords, RateLimits limits, IMailer mailer, MailOptions options, TimeProvider time, string site, ILogger<EmailService> log)
{
    const int Longest = 254;
    static readonly TimeSpan Day = TimeSpan.FromDays(1), ConfirmLasts = TimeSpan.FromDays(1), ResetLasts = TimeSpan.FromHours(1);
    const string Used = "This link doesn't work any more. It works once, and only for a while. Ask for a new one.";

    public bool Ready => mailer.Ready && site.StartsWith("https://");

    static string? Plain(string? address)
    {
        address = (address ?? "").Trim();
        return address.Length is > 5 and <= Longest && address.All(c => c is > ' ' and < (char)127) && MailAddress.TryCreate(address, out var read) && read.Address == address && read.Host.Contains('.') ? address : null;
    }

    static string HashOf(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    string LinkFor(long player, string address, TimeSpan lasts, string page)
    {
        string key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        store.AddEmailLink(HashOf(key), player, address, (time.GetUtcNow() + lasts).ToUnixTimeSeconds());
        // Behind the #, so that it never gets into a log on the way
        return $"{site.TrimEnd('/')}/#/{page}/{key}";
    }

    /// <summary>Mails a link that puts this address on the account.</summary>
    public async Task<(int Status, string? Problem)> AskAsync(long player, string? wanted, string? password)
    {
        if (!store.MayHaveEmail(player)) return (403, $"An email needs more than {Store.EmailAbove:N0}pp.");
        if (Plain(wanted) is not { } address) return (400, "This isn't an email address.");
        // Whoever has the address can choose a new password, so a browser that was left signed in isn't enough
        if (store.HasPassword(player) && await passwords.CheckAsync(player, password) is { Problem: { } wrong } no) return (no.Status, wrong);
        if ((limits.Take("email:" + player, 5, Day) ?? limits.Take("emailto:" + address.ToLowerInvariant(), 3, Day) ?? limits.Take("emails", options.PerDay, Day)) != null) return (429, "Too many mails were sent. Try again tomorrow.");
        // Nobody finds out here whose address it is
        if (store.PlayerOfEmail(address) is { } whose && whose != player) return (200, null);
        string link = LinkFor(player, address, ConfirmLasts, "email");
        try
        {
            await mailer.SendAsync(address, "Confirm your email for HighSaber", $"""
                Open this link to put this address on the HighSaber account {store.NameOf(player)}:

                {link}

                It works for a day. If this isn't your account, ignore this mail and nothing happens.
                """);
            return (200, null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning("A mail could not be sent: {Reason}", e.Message);
            return (502, "The mail couldn't be sent. Try again in a few minutes.");
        }
    }

    public string? Confirm(string? key) => store.TakeEmailLink(HashOf(key ?? ""), confirms: true) is { } link && store.MayHaveEmail(link.Player) && store.SetEmail(link.Player, link.Address) ? null : Used;

    /// <summary>Mails a link to choose a new password, if somebody has this address. The answer is the same either way, and as fast.</summary>
    public (int Status, string? Problem) Forgot(string? wanted, string from)
    {
        if (Plain(wanted) is not { } address) return (400, "This isn't an email address.");
        if ((limits.Take("forgot:" + from, 5, TimeSpan.FromHours(1)) ?? limits.Take("emailto:" + address.ToLowerInvariant(), 3, Day)) != null) return (429, "That was asked for too often. Try again tomorrow.");
        _ = Task.Run(async () =>
        {
            try
            {
                if (store.PlayerOfEmail(address) is not { } player || store.BanOf(player) != null || limits.Take("emails", options.PerDay, Day) != null) return;
                await mailer.SendAsync(address, "Choose a new HighSaber password", $"""
                    Open this link to choose a new password for the HighSaber account {store.NameOf(player)}:

                    {LinkFor(player, "", ResetLasts, "password")}

                    It works for an hour. If you didn't ask for this, ignore this mail and your password stays.
                    """);
            }
            catch (Exception e) { log.LogWarning("A mail could not be sent: {Reason}", e.Message); }
        });
        return (200, null);
    }

    public async Task<(long? Player, int Status, string? Problem)> ResetAsync(string? key, string? password)
    {
        // Before the link is used up
        if (PasswordService.Wrong(password ?? "") is { } wrong) return (null, 400, wrong);
        if (store.TakeEmailLink(HashOf(key ?? ""), confirms: false) is not { } link || store.BanOf(link.Player) != null) return (null, 403, Used);
        await passwords.SetAsync(link.Player, password!);
        log.LogInformation("Player {Player} chose a new password with a mailed link", link.Player);
        return (link.Player, 200, null);
    }
}

/// <summary>
/// Lets the owner into their mailbox (cloudflare/mail) and side sites without a password there: the place gets a code from the browser
/// and asks here whether it is real. A code is only good for the place it was made for.
/// </summary>
public sealed class OwnerDoor(TimeProvider time)
{
    public const string Mailbox = "mailbox";
    static readonly TimeSpan Lasts = TimeSpan.FromMinutes(1);
    readonly Lock changing = new();
    readonly Dictionary<string, (string To, DateTimeOffset Until)> codes = [];

    public string Open(string to)
    {
        string code = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var now = time.GetUtcNow();
        lock (changing)
        {
            foreach (var old in codes.Where(c => c.Value.Until < now).Select(c => c.Key).ToList()) codes.Remove(old);
            codes[code] = (to, now + Lasts);
        }
        return code;
    }

    /// <summary>True once for each code.</summary>
    public bool Knows(string? code, string to) { lock (changing) return code != null && codes.Remove(code, out var known) && known.To == to && known.Until >= time.GetUtcNow(); }
}
