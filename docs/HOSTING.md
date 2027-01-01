# Hosting HighSaber for free

One program is the server, the website and the coach Ayva, so there is nothing else to host. Its data is one folder.

| | Costs | On when | Good for |
|---|---|---|---|
| [Your PC](#your-pc) | nothing | your PC is on | playing at home |
| [Your PC with Tailscale](#tailscale) | nothing | your PC is on | playing anywhere, friends too |
| [Your PC with a tunnel](#public-without-a-domain-tailscale-or-port-forwarding) | nothing | your PC is on | public, without a domain, Tailscale or port forwarding |
| [A free Oracle Cloud VM](#a-server-that-is-always-on) | nothing; a card is needed to sign up | always | a public leaderboard |

**Recommended:** start with your PC and Tailscale. Move to the VM when others rely on it: copy the data folder and keep Ayva's model on your PC.

GitHub Pages and Cloudflare Pages can't run the server. Render's free plan sleeps when idle and loses its files. Google's free VM works, but 1 GB of traffic a month is only a few hundred replays.

## Your PC

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet run -c Release --project server/HighSaber.Server
```

Open http://localhost:7490 and choose **Link headset**. On the same Wi-Fi the headset finds the PC by itself. If Windows asks about the firewall, allow private networks.

## Settings

Give them after `--` (`dotnet run ... -- --Port 8000`) or as environment variables (`Coach__Address`).

| Setting | Default | |
|---|---|---|
| `Port` | 7490 | |
| `DataFolder` | `HighSaber` in your user's application data | Scores, replays and maps. Back this up. |
| `AdminKey` | none | At least 16 characters. Lets you link headsets from another device than the server. |
| `PublicUrl` | none | The address others use, such as `https://my-name.ngrok-free.app`. Signing in through a public address needs it. |
| `Sites` | none | Names under `PublicUrl`'s for small sites of their own, such as `benchmark,releases`. Each shows the files in `sites/<name>` of the data folder, or a short note while there are none |
| `SiteServer` | none | A program that answers for those sites instead, such as `http://127.0.0.1:7491`. Everything for their names goes there. It can let you in with your HighSaber account: `/api/sites/<name>/enter` leads your browser to its `/enter` with a code, and `/api/sites/<name>/check` tells it once whether the code is real. Only the owner of this server gets one |
| `Discord:Token` | none | The token of your [Discord bot](#discord-bot). Without it there is none. |
| `MovedFrom` | none | The name the server had before, such as `my-name.ngrok-free.app`. Pages opened there lead to `PublicUrl`; headsets are still answered. |
| `Launched` | 2026-12-23 | `true`, `false`, or the day from which it is true, such as `2026-12-23`. Maps are then only ranked through requests, also for the owner and rank admins. |
| `Downloads` | 2026-12-24 | `true`, `false`, or the day from which everyone can download the mod from the website. Before that only the owner and admins can. The files are those in the `Downloads` folder beside the server. |
| `Updates` | 2026-12-23 18:00 | The same for the mod bringing itself up to date. Left out, it follows `Downloads`. |
| `Countdown` | 2026-12-23 18:20 | From when every page counts down to `Downloads`. Left out, there is no countdown. |
| `Limits:From` | 2026-12-23 19:15 | From when too many requests in a minute get the answer 429. `false` turns the limits off. |
| `Limits:Visitors` | 10 | Requests a minute for each internet address that isn't signed in. |
| `Limits:Players` | 35 | Requests a minute for each account, on the site and in the mod together. |
| `Limits:Calls`, `Limits:Seconds` | 12, 4 | Opening a page makes several calls, and that counts as one request: up to 12 calls within 4 seconds. With 1, every call counts. |
| `Clips:Ahead` | `true` | Makes a video of every replay in the background, newest first, so that links play inside Discord: first the beginning of each, then whole ones. A link pasted before that plays the song with its cover. Needs `chromium` and `ffmpeg`. |
| `Clips:Gigabytes` | 20 | How much room the videos may take. The oldest go first. |
| `Clips:KeepHours` | 6 | Each video, and its copies, is deleted this long after it was made, and made again when someone asks. One that was deleted isn't made again ahead. Its page to watch and save it from is `/artifact/{score}`. |
| `Clips:GraphicsCard` | when there is one | Without it, only the first half minute of a replay is made. |
| `Clips:SvtAv2` | `svtav2` on the PATH | SVT-AV2's encoder. With it, the owner alone can have an AV2 copy of a whole video made (Video > Make an AV2 copy in HyperViewer): IVF, without sound, at preset 5, its fastest. It takes far longer than the video itself, and no browser plays AV2 yet. |
| (none) | | HEVC copies need only ffmpeg with libx265: the owner can have one of a whole video made (Video > Make an HEVC copy), an MP4 with the same sound, made on the processor with two threads at the lowest priority. |
| (files) | none | `trailer.mp4` and `trailer.jpg` in the data folder are the video at `/trailer`, which plays inside Discord too. |
| `NewAccounts:FreeAbovePp` | 1700 | Accounts with only a password have the limits below, and no replays are kept, until they have more pp than this or connect Steam or BeatLeader |
| `NewAccounts:ScoresPerHour`, `NewAccounts:AttemptsPerHour`, `NewAccounts:RequestsPerDay` | 20, 20, 3 | The most such an account can send. The headset sends the rest later |
| `NewAccounts:PerAddress`, `NewAccounts:PerHour` | 3, 60 | How many accounts can be made from one internet address in a day, and from everywhere in an hour |
| `Playlists:FromPp` | 2635 | The pp a player needs to make playlists |
| `Ranking:RulesFrom` | 2026-12-22T22:52:00 | The moment, on this PC's clock, from which new maps must follow the [ranking rules](#ranking-rules). Maps ranked before stay ranked |
| `Ranking:LikesAbove` | 39 | A map that isn't ranked yet needs more likes on BeatSaver than this. One with fewer can be requested again later. Negative: any number will do |
| `Ranking:Unranked` | `unranked.json` beside the server | Difficulties that are off the ranking whatever the rules say |
| `Ranking:MadeFrom` | 2021-04-01 | Maps first published on BeatSaver before this day can't be ranked any more |
| `Events` | `events.json` beside the server | The file with the [events](#events) |
| `News` | `news.json` beside the server | The file with the [news](#news) |
| `BeatLeader:ClientId`, `BeatLeader:ClientSecret` | none | Turns on [BeatLeader sign-in](#steam-and-beatleader-sign-in). |
| `BeatLeader:MostPlays` | 1000 | How many of a player's best plays are brought over |
| `BeatLeader:FirstPlayers` | 1500 | How many of the first players get a badge and their BeatLeader picture. Everyone gets the text about them |
| `BeatLeader:Owner` | 1 | Your player number. You get your own badge and don't count towards the first players |
| `Batches:Range` | none | BeatLeader's weekly ranked batches to rate ahead of time, such as `1-48`, or `all` ([how](#rating-maps-ahead-of-time)) |
| `Batches:Links` | none | Links to BeatLeader leaderboards or BeatSaver maps, separated by commas, to rate after `Batches:Range` |
| `Batches:VivifyAbove` | -1 | Also rates every Vivify map with more upvotes on BeatSaver than this, after everything else. Maps marked as made by AI are left out. `-1`: none. Only works together with `Batches:Range` |
| `Batches:PauseSeconds` | 60 | The pause after each batch |
| `Attempts:PerMap` | 50 | How many failed, quit and restarted runs of a player are kept on each difficulty, the newest. 0: all of them. A replay takes about a megabyte |
| `Storage:PerPlayerMB` | 500 | The most a player's replays may take. The oldest attempts go first, then replays of beaten runs. Best runs and pinned ones stay, and no score is ever lost |
| `Storage:TotalGB`, `Storage:KeepFreeGB` | 50, 5 | The most all replays may take, and what must stay free on the disk |
| `Monthly:LeastMaps` | 14 | A monthly batch with fewer approved maps is filled up with the most requested ones that follow the rules. 0: no filling |
| `Log:Days` | 14 | How long log files are kept. 0: no log files. |
| `Log:MostMegabytes` | 50 | The most one day's log may take |
| `Coach:Address` | `http://127.0.0.1:11435` | Where [Ayva](#ayva)'s model runs. Empty: no model. `Coach:Ollama`, the old name, still works |
| `Coach:Model` | `ayva` | |
| `Coach:Api` | `openai` | For a server with `/v1/chat/completions` (llama.cpp, vLLM, LM Studio), or `ollama` |
| `Coach:Pictures` | `true` | `false` for a model that can't see |
| `Coach:TimeoutSeconds` | 180 | |
| `Groove:Key` | none | Lets Ayva [hear the song](#hearing-the-song) |
| `Groove:Folder` | `ayva` in the data folder | Where the song program `groove.mjs` is ([how it is called](#hearing-the-song)) |

Without a reachable model Ayva still answers with what it measured in the replay.

## Events

`server/HighSaber.Server/events.json` lists them: a short `id` for the address, `name`, `about`, `starts` on the PC's clock, and the `maps`, each with `hash`, `mode` and `difficulty` as in the address of its page. The maps have to be ranked before the event. Restart the server after a change. An event takes scores for 31 days, unless it has an `ends`.

Only runs set while the event is on count. Each player's best run on each map adds up like their total pp. What counts is when a run reaches the server, so keep it on when an event ends.

Whoever clears a map gets the event's badge on their page. Once the event is over, places 1 to 5 get an award, and the ranking stays as it was at the end, also when pp change later. Players banned for good drop out of it.

## News

The panel in the game's main menu shows the events and your own short posts. `server/HighSaber.Server/news.json` lists the posts, each with `title`, `text` and `at`, a time on the PC's clock. Until that time a post stays hidden. A change shows without a restart.

Events get a picture from the covers of their hardest maps, up to six. For another one, put a square PNG into `EventPictures` beside `events.json` and name it there: `"picture": "better-tech.png"`. The event's playlist gets the same picture as its cover. Posts get a shape by their order in time: the first a triangle, the next a square, and so on.

An update of the server brings its own `news.json`. To keep yours apart from it, put it somewhere else and set `News` to its address.

## Always running on Linux

This builds a copy that needs no .NET installed, and starts it with the PC:

```
dotnet publish server/HighSaber.Server -c Release -r linux-x64 --self-contained \
  -p:AllowMissingPrunePackageData=true -o ~/.local/lib/highsaber
```

`~/.config/systemd/user/highsaber.service`:

```
[Unit]
Description=HighSaber

[Service]
ExecStartPre=-/bin/bash %h/.local/lib/highsaber/start.sh
ExecStart=%h/.local/lib/highsaber/HighSaber.Server
WorkingDirectory=%h/.local/lib/highsaber
EnvironmentFile=-%h/.config/highsaber.env
Restart=on-failure

[Install]
WantedBy=default.target
```

Start it with `systemctl --user enable --now highsaber`. `loginctl enable-linger` keeps it running while you're signed out. Settings go in `~/.config/highsaber.env`, one per line, with `__` for `:` (`Coach__Model=ayva`), followed by `systemctl --user restart highsaber`. For a new version, run `git pull` and `scripts/release.sh`.

## Rating maps ahead of time

A map is rated when the owner or a rank admin first opens or plays it (until `Launched` is `true`), or with the monthly batch of [approved requests](#requested-maps-and-helpers). `Batches:Range=1-48` also rates what BeatLeader ranked in its weekly batches 1 to 48, oldest first, with HighSaber's own stars. The numbers are those on beatleader.com: batch 1 began on 19 August 2022, and the maps BeatLeader started with belong to none. Batches 1 to 48 are about 820 difficulties of 370 maps. `all` takes every ranked map: those of no batch first, then each batch. That is about 4,000 difficulties and takes a few hours.

The website shows how far it is. After a restart it goes on where it was, and map files are deleted once they are rated.

## Requested maps and helpers

Signed-in players can request a map with **Maps > Requested maps**, or from the headset with **Request ranking** in HighSaber and in the Better Song Search fork. Everyone can see that list. Rank admins also have a **Requests** page to approve or decline. A map that the checker declined can be approved once rank admins have cast three overrule votes. The owner's vote counts as all three, so the owner can overrule the checker alone; another rank admin's vote counts as one. The maps most players asked for come first. Approved maps are rated together on the 1st of each month, at midnight on the server's clock, or as soon as the server is on and has finished its other ranking. Scores set before then get their pp at that moment. With fewer than 14 approved maps, the most requested ones that follow the rules are added.

On a run's page, rank admins can also have its replay removed when the next batch comes out. The score stays.

As the owner, open a player's page to make them an **Admin** (can kick and ban players) or a **Rank admin** (answers requests, can re-rank everything, and until `Launched` is `true`, maps they open are ranked right away). Only the owner can change roles.

Admins find **Moderation** on a player's page: a kick signs the player out everywhere, a ban for a time or for good also keeps them out. Bans are lifted under **Edit profile** on your own page. Only the owner can kick or ban an admin. Every player can **Block** another, who then can't open their page, plays and replays while signed in. Admins still can.

## Ranking rules

The website's **Ranking rules** page lists them. From `Ranking:RulesFrom` on, a map that isn't ranked yet has to pass the checker (`Ratings/RankingRules.cs`), whichever way it comes in. Maps ranked before stay ranked. `unranked.json` lists difficulties that are off the ranking for good. The checker looks at every requested map within a few minutes, declines the difficulties that break a rule, and shows rank admins what else to look at. Rank admins can't approve what breaks a rule. After a change to a rule, raise `RankingRules.Version`, and waiting maps are checked again.

## Logs

One file a day in `logs` in the data folder: starts, sign-ins, uploads, imports, errors, and requests that change something or fail. The same lines go to the console. `Logging:LogLevel:HighSaber.Requests=Debug` adds every request.

## Steam and BeatLeader sign-in

Signing in brings a player's best BeatLeader plays to HighSaber, which gives them its own stars, pp and ranks. Each map is downloaded once to rate it and then deleted; that takes about two seconds per play, so 1000 plays take around half an hour in the background. A replay is fetched the first time someone opens it.

**Steam** needs no setup. Plays only come along if BeatLeader knows the Steam account.

**BeatLeader** needs an app of your own:

1. Sign in on [beatleader.com](https://beatleader.com) and link Discord to your account. BeatLeader requires that for apps.
2. Create an app on its developer page with the redirect URL `http://localhost:7490/auth/beatleader/callback`, or `<PublicUrl>/auth/beatleader/callback` for a public server, and the `profile` scope.
3. Set `BeatLeader:ClientId` and `BeatLeader:ClientSecret`, and restart. Keep the secret to yourself.

Someone who is signed in can link their own headset without the `AdminKey`.

## Public without a domain, Tailscale or port forwarding

A tunnel program on the PC connects outwards and gives you an https address. Everyone with the address can see the leaderboard. They can't link headsets without signing in or your `AdminKey`.

| | Address | Limits |
|---|---|---|
| `cloudflared tunnel --url http://localhost:7490` | new at every start | no account; meant for testing, without any promise that it stays up ([Quick Tunnels](https://developers.cloudflare.com/tunnel/get-started/quick-tunnels/)) |
| `ngrok http 7490` | always the same | free account; 1 GB and 20,000 requests a month, a warning page before the site ([limits](https://ngrok.com/docs/pricing-limits/free-plan-limits)) |

Visitors have to sign in before Ayva's model works for them. Set `PublicUrl` to the address, or nobody can sign in through it. That makes a fixed address the better one for sign-in. Replays cost the most traffic: the viewer itself is about 3 MB, but each map a visitor watches is downloaded once, usually 5 to 15 MB and more for Vivify maps.

## With your own domain

HighSaber's own server runs at `highsaber.ing` this way: everything stays on the PC, and a [Cloudflare Tunnel](https://developers.cloudflare.com/tunnel/get-started/) brings visitors to it without an open port. It needs a domain in a Cloudflare account; the free plan is enough.

1. Create a tunnel with the public hostname `highsaber.ing` and the service `http://localhost:7490`. Cloudflare adds the DNS record.
2. Run `cloudflared tunnel run` on the PC with the tunnel's token in `TUNNEL_TOKEN`. Keep the token to yourself.
3. Set `PublicUrl` to `https://highsaber.ing` and restart HighSaber. For BeatLeader sign-in, also change the redirect URL of your app there.

The free plan takes uploads of [up to 100 MB](https://developers.cloudflare.com/cache/concepts/default-cache-behavior/#upload-limits).

**Mods Before Sunday** is at `mbs.` under the same name: add the public hostname `mbs.highsaber.ing` to the tunnel with the same service.

**The converter** is at `converter.` under the same name: a program of its own (`converter/`) that turns videos and audio into ANCL, ANNE and VMF1 files on the processor, one at a time at the lowest priority, and deletes them after 6 hours. Run `converter/deploy.sh` on the PC, then add the public hostname `converter.highsaber.ing` to the tunnel with the service `http://127.0.0.1:7495`. The backup doesn't run it, so the converter is away while the backup leads. Limits and settings: `converter/README.md`.

**Search engines** find `robots.txt` and `sitemap.xml` at the site's name and at `mbs.`, written by the server for each name, and at `mods.mbs.` as files of its page. The site's sitemap lists its fixed pages and each player, map, clan, event, playlist and play, at addresses without a # that the website opens like the ones with it. Failed runs, attempts and anything behind a sign-in stay out, and search engines' visits to a play make no video. Submit each `https://…/sitemap.xml` in Google Search Console. With Cloudflare's managed robots.txt on, Cloudflare puts its lines in front of the server's.

**IndexNow** tells Bing (and with it DuckDuckGo, Yahoo and Ecosia), Yandex, Seznam and Naver at once that pages changed. Put a key of your own, 32 letters and digits (`openssl rand -hex 16`), as `IndexNow=…` into `~/.config/highsaber.env` on both servers. The server then serves it at `/{key}.txt` for the site's name and `mbs.`, and each new version tells IndexNow about the fixed pages and those it hasn't been told about yet (`indexnow-pages.txt` in the data folder), from the server that isn't the backup (the log says `IndexNow for …: 200`; 202 means the key is checked later). `cloudflare/mbs-mods/deploy.sh` puts the same key on `mods.mbs.` and tells IndexNow after each deploy. Keep the key out of the repository.

**The list of mods at `mods.mbs.`** is a page on Cloudflare (`cloudflare/mbs-mods`). It shows the mods that MBS can install for each version of Beat Saber, read in the browser from ModsBeforeFriday's list, HighSaber's releases and this server. Its form sends requests to put a mod on MBS to this server, which keeps them in its database. Admins approve or decline them on their account page (**Mods asked for on Mods Before Sunday**). An approved mod is then in MBS's list and on the page, for the version of Beat Saber it was asked for; **Take off MBS** removes it again. One address can send 3 requests a day, and up to 200 can wait at once.

1. Put your domain into `cloudflare/mbs-mods/wrangler.toml`, `public/robots.txt` and `public/sitemap.xml`, and your server's address into the `home` line of `public/index.html` and the `connect-src` of `public/_headers`.
2. Run `./deploy.sh` in `cloudflare/mbs-mods` (it runs `npx wrangler deploy` with the IndexNow key, see below). Cloudflare adds the name and a certificate of its own for it. A name two levels down, like `mods.mbs.`, isn't covered by the free certificate of the domain, so it can't go through the tunnel instead. It works on the free plan.
3. `PublicUrl` has to be the https address, so that this server lets the page at `https://mods.mbs.` read its answers.

## A second server for when the PC is off

Two PCs can share one address. The main one does all the work, and the backup copies its database, replays, maps and program every minute. When Cloudflare has had no server at `PublicUrl` for a minute, the backup takes over. When the main one is back, it first collects everything from the backup and then leads again. During the change, visitors are asked to try again in a moment and headsets send their scores a little later.

**The backup never runs a model.** Ayva only lists what was measured. New maps aren't rated there either, because BeatLeader's rating uses small neural networks: their scores are kept and get their pp once the main server is back.

It needs [your own domain](#with-your-own-domain) and a private network between the two, such as [Tailscale](#tailscale). Set on both:

| Setting | Main server | Backup |
|---|---|---|
| `Relay:Key` | a random secret of at least 32 characters | the same |
| `Relay:Other` | where the backup is, such as `http://100.64.0.2:7490` | where the main server is |
| `Relay:Backup` | | `true` |
| `Relay:Tunnel` | `cloudflared tunnel --no-autoupdate run` | the same |
| `TUNNEL_TOKEN` (environment) | the tunnel's token | the same |
| `PublicUrl` | the address | the same |

- **Don't run `cloudflared` as a service of its own then.** HighSaber opens the tunnel only while it leads, so visitors never reach both.
- To change its part, HighSaber ends with code 75 and has to be started again: `Restart=on-failure` in the systemd service does that.
- **New versions can be released on either server** with `scripts/release.sh` in a checkout there. It also fetches the newest Vivify for the downloads page (`scripts/vivify-downloads.py`), which needs Python 3.
  - Released on the main server, the backup takes it over within a minute or two.
  - Released on the backup while the main server is off, the main server takes it over when it is next up: it copies the new version, starts again with it, collects the scores, and only then leads again. Until then the backup goes on.
  - The newer build counts, so neither server goes back to an older one. To go back, release the older checkout again.
  - Both services need `ExecStartPre=-/bin/bash %h/.local/lib/highsaber/start.sh`, which puts the new version in place. If it doesn't get to run in three starts, the version before comes back and that one isn't tried again.
- **A page while they change.** Without a server, Cloudflare shows its error 1033. `cloudflare/moving.js` is a small Worker that says "Changing server" and when it will be over instead, but only if the other server was there in the last minutes. Without a second server, or when that one doesn't come, visitors still get Cloudflare's error. Put your domain into `cloudflare/wrangler.toml` and run `npx wrangler deploy` in that folder. Only pages go through it, so the free plan is enough.
- If the main server dies suddenly, runs of its last minute are added when it is back. Other changes of that minute, such as a new account, are lost if the backup took over.
- **Programs at `SiteServer`** can run on both. `Relay:Also:<name>` is a full path to a folder that both servers keep the same, such as that program's data; the name is the same on both. What changes on the backup while it leads comes back to the main server before that one leads again. Each server starts the program itself.
- `Relay:AfterSeconds` (60) and `Relay:EverySeconds` (60) change the times.
- The backup holds everything the main server has, also password hashes. Only use a PC you trust.

## Email

**Emails on accounts.** The owner, admins and players over 5,000pp can put their own email on their account, sign in with it, and get a new password when they forgot theirs. Nothing about it is shown until your server can send mail:

1. Add your domain in Cloudflare under Email Service, Email Sending. Sending to anyone needs the Workers Paid plan; the free plan only sends to addresses you verified there.
2. Make an API token that may send email.
3. Set `Mail:Account` (your Cloudflare account ID), `Mail:Token` and `Mail:From` (such as `no-reply@example.com`), and `PublicUrl` with https. `Mail:PerDay` (200) limits how many mails go out in a day.

**A mailbox for yourself.** `cloudflare/mail` is a Worker that takes the mails of one address, forwards them to your own inbox and shows them on a page that only the owner of the HighSaber server can open. You can also write, answer and forward mails there, with CC, BCC, files and pictures. Spam and scams are put into folders of their own, with the reasons. It works on the free plan.

1. Put your address, domain and server into `cloudflare/mail/wrangler.toml` and run `npx wrangler deploy` there.
2. Turn on Email Routing for the domain, verify your own inbox as a destination address, and add a rule that sends your address to the Worker `highsaber-mail`.
3. Run `npx wrangler secret put FORWARD_TO` with your own inbox.

- To sign in, the page asks HighSaber whether you are its owner. HighSaber expects the page at `https://mail.` and your domain; set `Mailbox` if it is elsewhere. While HighSaber is off, a link can be mailed to your inbox instead.
- `me.gif` is your picture until you choose another under **Profile**, where your name, signature and color are too.
- Pictures from elsewhere and players for YouTube, Vimeo and Spotify links load only after a click.
- The page keeps the newest 2,000 mails you got, and 1 GB of files.
- Some mail providers refuse mail from domains that are only a few days old. Mails that can't be forwarded stay on the page as a whole, with their files, for the newest 100.

**Its helper on your own server.** Cloudflare's free plan only sends to addresses you verified. A small Python program on your own server sends your mails instead, and asks a model there about scams. It opens no port: it asks the mailbox for work every 15 seconds.

1. Run `bash cloudflare/mail/helper/install.sh` on the server. It needs Python 3.11 and systemd.
2. Run `~/.local/lib/highsaber-mail/mailhelper.py setup https://mail.example.com`, open the link it shows, compare the code and allow it.
3. Run `~/.local/lib/highsaber-mail/mailhelper.py smtp` and enter the login of a mail service that may send for your domain. It is kept on that server only, in `~/.config/highsaber-mail.json`.

- Most home connections can't hand mail to other mail servers themselves: port 25 is closed, and the big providers refuse home addresses. So step 3 needs a mail service that takes mail on port 587 or 465, and your domain has to be confirmed there with the DNS records it shows you. Without them, mails end up in spam folders.
- For the model, run LM Studio, Ollama or llama.cpp on the server. The usual one is `google/gemma-3-4b` in LM Studio at `http://127.0.0.1:1234/v1`. For another, add `"model": {"address": "http://127.0.0.1:11434/v1", "name": "gemma3:4b"}` to the file above.
- The model only adds to what the fixed rules found: it can move a mail to Spam or Scams if the rules had doubts too, and never calls one safe.

**Your mails over IMAP.** The helper can also keep a mail server with a copy of every mail, for mail apps and for programs that sort mail, such as EmailLm. It uses [Dovecot](https://www.dovecot.org) 2.4 or later, which it runs as your own user, next to one that the system may have.

1. Install Dovecot. On Arch and EndeavourOS: `sudo pacman -S dovecot`. Its system service isn't needed.
2. Run `~/.local/lib/highsaber-mail/mailhelper.py imap`. It asks for a user name and a new password.
3. In the program, enter the server `127.0.0.1`, port `1143` without encryption (or `1993` with SSL/TLS), and that user name and password.

- Reading, moving and deleting a mail counts on both sides within a minute. The folders are Inbox, Sent, Spam and Scams.
- A mail in a folder that a program made, such as Bills, stays where it was on the page. One moved to Trash is deleted there.
- The page keeps the newest 2,000 mails. The mail server keeps the older ones that have been copied to it.
- Only programs on the server reach it. For other devices in your home network, run `mailhelper.py imap --network`: they use port 1993 with SSL/TLS and have to accept its self-made certificate. Never open that port in your router.
- It doesn't send. Mails are sent from the page or the iPhone app, or by a program with the login of your mail service.
- Forgot the password? Run step 2 again. Mails are in `~/.local/share/highsaber-imap`, and `systemctl --user disable --now highsaber-imap` turns it off.
- If the server stops in the middle of sending, the page says that the mail may not have been sent. It isn't sent again by itself.

**The dataset.** Each mail in Spam and Scams is also added to a dataset, on the page **Dataset**. The private file has them as they came. For the public one, at `/dataset` and `/dataset.jsonl`, the model on your server marks what is private, fixed rules take out addresses, numbers, links and codes on top, and a mail is added only once you looked at the result and chose **Make public**. You can take one back, but not from people who downloaded it before.

## Discord bot

It shows ranks, scores, replays, previews, maps, clans and what changed among them, batches and events. Players connect their account with `/login`. People who may manage a Discord server choose with `/feed` where clan changes and new batches are posted.

1. Open [Discord's developer portal](https://discord.com/developers/applications), choose New Application and give it a name.
2. Open Bot there, press Reset Token and copy the token. Whoever has it controls the bot, so keep it to yourself and out of the repository.
3. Add `Discord__Token=…` to `~/.config/highsaber.env` and restart with `systemctl --user restart highsaber`. With two servers, do it on both, or the bot is silent while the backup leads.

The server does the rest: it tells Discord the commands and where to send them (`PublicUrl`, which has to begin with `https://`), and the log says `The Discord bot is ready`, with the link that adds it to a server. The same link is then on the website's Discover page. Nothing stays connected to Discord, and only requests that Discord signed are answered.

Everybody on Discord sees what somebody who isn't signed in sees on the website. A replay opens in HyperViewer from a button; it also plays in Discord where the server [makes videos](#settings).

Clan changes are written down from the first start with this version on, so there is nothing from before it.

## Tailscale

[Tailscale](https://tailscale.com/download) is a private network between your own devices, free for personal use.

**Only for you.** Install it on the PC and sign in. Any device in your tailnet opens `http://<name of the PC>:7490`. In the mod, type the PC's name or its `100.x.y.z` address (shown by `tailscale ip -4`) and press Link headset.

The headset must be in the tailnet too. Tailscale has an Android app, but its documentation doesn't mention Quest and HighSaber wasn't tested with it there. At home you don't need it: the headset uses the Wi-Fi.

**For friends as well, and for a headset without Tailscale.** [Funnel](https://tailscale.com/kb/1223/funnel) gives the PC a public https address:

```
tailscale funnel --bg 7490
```

It prints an address like `https://my-pc.tail1234.ts.net`. Type it in the mod or open it in a browser. This makes your leaderboard public. Visitors can look at it. To link a headset they need your `AdminKey` or to [sign in](#steam-and-beatleader-sign-in), which needs `PublicUrl` set to this address. `tailscale funnel --https=443 off` ends it (`tailscale funnel reset` if that fails).

## Ayva

The coach is called Ayva: **A**ssistant for **Y**our **V**R **A**ccuracy. It measures a run by itself. A model puts that into words, after looking at pictures of the run: its accuracy over time, and the swings around the worst moments.

This repository has the bridge to the model, not the model. `server/HighSaber.Server/Coach` measures the run (`CoachReport`, `CoachFindings`), draws the pictures (`ReplayPictures`), writes the question and checks the answer (`CoachService`). Any model works if a server offers it at `/v1/chat/completions` (llama.cpp, vLLM, LM Studio) or as Ollama does: set `Coach__Address` and `Coach__Model`, and `Coach__Api=ollama` for Ollama. The coach is still called Ayva. If the model can't see, set `Coach__Pictures=false`, which saves a try. Without a model, Ayva shows the measured findings alone.

The question also says how the body moved: ducks, drift and an estimate of the steps (`BodyEstimate`), worked out from the head. It counts only the steps that the player's way needed; avatars in HyperViewer also shift from foot to foot. That starts in January 2027; `Coach__BodyFrom` sets another time.

To work on what Ayva says, run any small model that can see pictures in one of those servers and point `Coach__Address` at it. The question it gets is in `CoachService`.

### Hearing the song

A program that finds the parts of a song lets Ayva say that the same part goes wrong each time it returns. The server runs `node groove.mjs` in `Groove__Folder` and talks to it in JSON (`MusicService`):

- in, on standard input: `{song, bpm, device, key, secret}`. `song` is the path of an Ogg file, `device` a random value for the device that asked;
- out, on standard output: `{tempo, sections: [{start, end, group, energy}]}`, times in seconds. Sections with the same `group` sound alike.

It is off until `Groove__Key` is set. Each song is analyzed once. The program isn't part of this repository.

### On another PC

The server can stand anywhere while Ayva's model runs on a PC with a graphics card. On that PC, install Tailscale, start the model's server, and let your tailnet, and nobody else, reach it:

```
tailscale serve --bg --tcp=11435 tcp://localhost:11435
```

Never use Funnel for this: it has no password. On the server, set `Coach__Address=http://100.x.y.z:11435` with the PC's `tailscale ip -4` address. If the PC is off, the coach answers without the model after five seconds.

## A server that is always on

Oracle Cloud's [Always Free](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm) Arm machine (2 cores, 12 GB memory) is more than HighSaber needs. Oracle may take back machines that stay idle, so keep a copy of the data.

1. Create an Ampere A1 machine with Ubuntu. Leave its firewall as it is: no port has to be opened.
2. On it, install [Docker](https://docs.docker.com/engine/install/ubuntu/) and [Tailscale](https://tailscale.com/kb/1031/install-linux).
3. Get the code and start it:
   ```
   git clone https://github.com/trail-b1az3r/high-saber && cd high-saber
   echo "HIGHSABER_ADMIN_KEY=$(openssl rand -hex 16)" > .env
   sudo docker compose up -d --build
   sudo tailscale funnel --bg 7490
   ```
4. Open the address it prints, choose Link headset, and use the key from `.env`.

For the model on your PC, add `HIGHSABER_COACH=http://100.x.y.z:11435` to `.env` and run `sudo docker compose up -d` again.

For sign-in, add `HIGHSABER_PUBLIC_URL=<the address Tailscale printed>`, and for BeatLeader `HIGHSABER_BEATLEADER_ID` and `HIGHSABER_BEATLEADER_SECRET`.

Update: `git pull && sudo docker compose up -d --build`. Back up: `sudo docker compose cp highsaber:/data backup`.
