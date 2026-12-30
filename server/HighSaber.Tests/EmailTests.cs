using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using HighSaber.Server.Accounts;
using HighSaber.Server.Data;
using Microsoft.Extensions.DependencyInjection;

namespace HighSaber.Tests;

sealed class FakeMailer : IMailer
{
    public readonly ConcurrentQueue<(string To, string Text)> Sent = new();
    public bool Ready { get; set; } = true;
    public Task SendAsync(string to, string subject, string text) { Sent.Enqueue((to, text)); return Task.CompletedTask; }
    /// <summary>What is in the link of the next mail. Some are sent after the answer.</summary>
    public async Task<string> Key(string page)
    {
        for (int i = 0; i < 100; i++, await Task.Delay(50)) if (Sent.TryDequeue(out var mail)) return Regex.Match(mail.Text, $"https://test\\.example/#/{page}/([0-9a-f]{{64}})").Groups[1].Value;
        throw new InvalidOperationException("No mail came.");
    }
}

public sealed class EmailTests : IDisposable
{
    const string Password = "long enough one", Address = "ann@example.com";
    readonly App app = new();
    readonly FakeMailer mailer = new();
    public EmailTests()
    {
        app.Extra = services => services.AddSingleton<IMailer>(mailer);
        app.Settings["PublicUrl"] = "https://test.example";
    }
    public void Dispose() => app.Dispose();

    HttpClient Browser() => app.CreateClient(new() { BaseAddress = new("https://test.example"), AllowAutoRedirect = false });

    /// <summary>The first account made is the owner's, who may have an email.</summary>
    async Task<HttpClient> SignUp(string name)
    {
        var browser = Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/api/account/signup", new { name, password = Password })).StatusCode);
        return browser;
    }
    static Task<HttpResponseMessage> Ask(HttpClient browser, string address, string password = Password) => browser.PutAsJsonAsync("/api/account/email", new { address, password });
    async Task<HttpClient> WithEmail()
    {
        var ann = await SignUp("Ann");
        Assert.Equal(HttpStatusCode.OK, (await Ask(ann, Address)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Browser().PostAsJsonAsync("/api/account/email/confirm", new { key = await mailer.Key("email") })).StatusCode);
        return ann;
    }
    Task<HttpResponseMessage> SignIn(string name, string password = Password) => Browser().PostAsJsonAsync("/api/account/signin", new { name, password });

    [Fact]
    public async Task An_email_counts_once_it_is_confirmed_and_then_signs_in()
    {
        var ann = await SignUp("Ann");
        Assert.Equal(HttpStatusCode.Forbidden, (await Ask(ann, Address, "not the password")).StatusCode);
        foreach (string wrong in new[] { "", "ann", "ann@home", "a b@example.com", "Ann <ann@example.com>", "ann@example.com\r\nBcc: x@example.com" }) Assert.Equal(HttpStatusCode.BadRequest, (await Ask(ann, wrong)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Ask(ann, Address)).StatusCode);
        string key = await mailer.Key("email");
        Assert.Null((string?)(await App.Json(await ann.GetAsync("/api/account")))["email"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await SignIn(Address)).StatusCode);
        // A link for an email doesn't change passwords
        Assert.Equal(HttpStatusCode.Forbidden, (await Browser().PostAsJsonAsync("/api/account/email/password", new { key, password = "another long one" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Browser().PostAsJsonAsync("/api/account/email/confirm", new { key })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Browser().PostAsJsonAsync("/api/account/email/confirm", new { key })).StatusCode);
        Assert.Equal(Address, (string?)(await App.Json(await ann.GetAsync("/api/account")))["email"]);
        Assert.Equal(HttpStatusCode.OK, (await SignIn("ANN@example.com")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignIn("Ann")).StatusCode);
        // Nobody else sees it
        Assert.DoesNotContain(Address, await Browser().GetStringAsync("/api/players"));
        Assert.Equal(HttpStatusCode.OK, (await ann.DeleteAsync("/api/account/email")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SignIn(Address)).StatusCode);
    }

    [Fact]
    public async Task A_forgotten_password_is_replaced_with_a_mailed_link()
    {
        var ann = await WithEmail();
        Assert.Equal(HttpStatusCode.OK, (await Browser().PostAsJsonAsync("/api/account/email/forgot", new { address = Address })).StatusCode);
        string key = await mailer.Key("password");
        // A password that is too short doesn't use the link up
        Assert.Equal(HttpStatusCode.BadRequest, (await Browser().PostAsJsonAsync("/api/account/email/password", new { key, password = "short" })).StatusCode);
        var browser = Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/api/account/email/password", new { key, password = "another long one" })).StatusCode);
        Assert.Equal("Ann", (string?)(await App.Json(await browser.GetAsync("/api/account")))["player"]!["name"]);
        // The others are signed out, the old password and the link are gone
        Assert.Null((await App.Json(await ann.GetAsync("/api/account")))["player"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await SignIn("Ann")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignIn("Ann", "another long one")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Browser().PostAsJsonAsync("/api/account/email/password", new { key, password = "a third long one" })).StatusCode);
    }

    [Fact]
    public async Task Nobody_finds_out_who_has_an_address()
    {
        await WithEmail();
        var bob = await SignUp("Bob");
        // Bob is no admin and has no pp
        Assert.Equal(HttpStatusCode.Forbidden, (await Ask(bob, "bob@example.com")).StatusCode);
        app.Services.GetRequiredService<Store>().SetRoles(2, new(true, false, false));
        var known = await Ask(bob, Address);
        var unknown = await Browser().PostAsJsonAsync("/api/account/email/forgot", new { address = "nobody@example.com" });
        Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        await Task.Delay(300);
        Assert.Empty(mailer.Sent);
        // Not many mails to one address
        for (int i = 0; i < 2; i++) await Browser().PostAsJsonAsync("/api/account/email/forgot", new { address = "nobody@example.com" });
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Browser().PostAsJsonAsync("/api/account/email/forgot", new { address = "nobody@example.com" })).StatusCode);
    }

    [Fact]
    public async Task Without_a_way_to_send_nothing_about_email_is_there()
    {
        mailer.Ready = false;
        var ann = await SignUp("Ann");
        Assert.False((bool)(await App.Json(await ann.GetAsync("/api/account")))["mails"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await Ask(ann, Address)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Browser().PostAsJsonAsync("/api/account/email/forgot", new { address = Address })).StatusCode);
    }

    [Fact]
    public async Task A_deleted_account_can_not_be_entered_by_email()
    {
        await SignUp("Owner");
        var bob = await SignUp("Bob");
        var store = app.Services.GetRequiredService<Store>();
        Assert.True(store.SetEmail(2, Address));
        Assert.Equal(HttpStatusCode.OK, (await bob.PostAsJsonAsync("/api/account/delete", new { typed = "Bob\\" + Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SignIn(Address)).StatusCode);
        store.Erase(2);
        Assert.Null(store.EmailOf(2));
    }

    [Fact]
    public async Task Only_the_owner_gets_into_the_mailbox_and_a_code_works_once()
    {
        var owner = await SignUp("Ann");
        var bob = await SignUp("Bob");
        Assert.Equal("/#/signin", (await Browser().GetAsync("/api/mailbox")).Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/mailbox")).StatusCode);
        string to = (await owner.GetAsync("/api/mailbox")).Headers.Location!.ToString();
        Assert.Matches("^https://mail\\.test\\.example/enter\\?code=[0-9a-f]{64}$", to);
        Task<HttpResponseMessage> Check(string key) => Browser().PostAsJsonAsync("/api/mailbox/check", new { key });
        Assert.Equal(HttpStatusCode.Forbidden, (await Check(new string('a', 64))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Check(to[^64..])).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Check(to[^64..])).StatusCode);
    }

    [Fact]
    public async Task Only_the_owner_gets_into_a_side_site_and_a_code_is_for_that_site_only()
    {
        app.Settings["Sites"] = "papers, board";
        app.Settings["SiteServer"] = "http://127.0.0.1:1";
        var owner = await SignUp("Ann");
        var bob = await SignUp("Bob");
        async Task<string> Enter(HttpClient who, string site) => (await who.GetAsync($"/api/sites/{site}/enter")).Headers.Location!.ToString();
        Assert.Equal("/#/signin?to=papers", await Enter(Browser(), "papers"));
        Assert.Equal("https://papers.test.example/enter?problem=not-owner", await Enter(bob, "papers"));
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/api/sites/elsewhere/enter")).StatusCode);
        async Task<string> Code(string site)
        {
            string to = await Enter(owner, site);
            Assert.Matches($"^https://{site}\\.test\\.example/enter\\?code=[0-9a-f]{{64}}$", to);
            return to[^64..];
        }
        async Task<HttpStatusCode> Check(string path, string key) => (await Browser().PostAsJsonAsync("/api/" + path, new { key })).StatusCode;
        string code = await Code("papers");
        Assert.Equal(HttpStatusCode.OK, await Check("sites/papers/check", code));
        Assert.Equal(HttpStatusCode.Forbidden, await Check("sites/papers/check", code));
        Assert.Equal(HttpStatusCode.Forbidden, await Check("sites/board/check", await Code("papers")));
        Assert.Equal(HttpStatusCode.Forbidden, await Check("mailbox/check", await Code("papers")));
        string mail = (await owner.GetAsync("/api/mailbox")).Headers.Location!.ToString();
        Assert.Equal(HttpStatusCode.Forbidden, await Check("sites/papers/check", mail[^64..]));
    }
}
