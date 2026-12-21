# Hosting HighSaber for free

One program is the server, the website and the coach, so there is nothing else to host. Its data is one folder.

| | Costs | On when | Good for |
|---|---|---|---|
| [Your PC](#your-pc) | nothing | your PC is on | playing at home |
| [Your PC with Tailscale](#tailscale) | nothing | your PC is on | playing anywhere, friends too |
| [A free Oracle Cloud VM](#a-server-that-is-always-on) | nothing; a card is needed to sign up | always | a public leaderboard |

**Recommended:** start with your PC and Tailscale. Move to the VM when others rely on it: copy the data folder and keep the coach's model on your PC.

GitHub Pages and Cloudflare Pages can't run the server. Render's free plan sleeps when idle and loses its files. Google's free VM works, but 1 GB of traffic a month is only a few hundred replays.

## Your PC

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet run -c Release --project server/HighSaber.Server
```

Open http://localhost:7490 and choose **Link headset**. On the same Wi-Fi the headset finds the PC by itself. If Windows asks about the firewall, allow private networks.

## Settings

Give them after `--` (`dotnet run ... -- --Port 8000`) or as environment variables (`Coach__Model`).

| Setting | Default | |
|---|---|---|
| `Port` | 7490 | |
| `DataFolder` | `HighSaber` in your user's application data | Scores, replays and maps. Back this up. |
| `AdminKey` | none | At least 16 characters. Lets you link headsets from another device than the server. |
| `Coach:Ollama` | `http://127.0.0.1:11434` | Where the model runs. Empty: no model. |
| `Coach:Model` | `qwen3:4b` | |
| `Coach:Api` | `ollama` | `openai` for a server with `/v1/chat/completions` (llama.cpp, vLLM, LM Studio) |
| `Coach:TimeoutSeconds` | 120 | |
| `Viewer:Folder` | none | Your own web build of ArcViewer. Empty: version 0.8.1 is downloaded once into the data folder. |
| `Viewer:Download` | `true` | `false`: never download it. Replays can't be watched on the website then. |

Without a reachable model the coach still answers with what it measured in the replay.

## Tailscale

[Tailscale](https://tailscale.com/download) is a private network between your own devices, free for personal use.

**Only for you.** Install it on the PC and sign in. Any device in your tailnet opens `http://<name of the PC>:7490`. In the mod, type the PC's name or its `100.x.y.z` address (shown by `tailscale ip -4`) and press Link headset.

The headset must be in the tailnet too. Tailscale has an Android app, but its documentation doesn't mention Quest and HighSaber wasn't tested with it there. At home you don't need it: the headset uses the Wi-Fi.

**For friends as well, and for a headset without Tailscale.** [Funnel](https://tailscale.com/kb/1223/funnel) gives the PC a public https address:

```
tailscale funnel --bg 7490
```

It prints an address like `https://my-pc.tail1234.ts.net`. Type it in the mod or open it in a browser. This makes your leaderboard public. Visitors can look at it, but can't link a headset without your `AdminKey`. `tailscale funnel --https=443 off` ends it (`tailscale funnel reset` if that fails).

No Tailscale account? `cloudflared tunnel --url http://localhost:7490` also gives a public address, but a new one at every start ([Quick Tunnels](https://developers.cloudflare.com/tunnel/get-started/quick-tunnels/)).

## The coach's model on another PC

The server can stand anywhere while the model runs on a PC with a graphics card, reached over Tailscale.

On the PC with the model:

1. Install Tailscale and [Ollama](https://ollama.com/download).
2. Get a model: `ollama pull qwen3:4b`. For **your own model**, write a file named `Modelfile` with one line, then run `ollama create highsaber-coach`:
   ```
   FROM C:\models\my-model.gguf
   ```
   A folder with safetensors works too ([which kinds](https://docs.ollama.com/import)). A LoRA adapter needs `FROM <the model it was trained on>` and `ADAPTER <its folder>`.
3. Let your tailnet, and nobody else, reach Ollama:
   ```
   tailscale serve --bg --tcp=11434 tcp://localhost:11434
   ```
   Never use Funnel for this: Ollama has no password.

On the server, with the PC's `tailscale ip -4` address:

```
dotnet run -c Release --project server/HighSaber.Server -- --Coach:Ollama http://100.x.y.z:11434 --Coach:Model highsaber-coach
```

If the PC is off, the coach answers without the model after five seconds.

## A server that is always on

Oracle Cloud's [Always Free](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm) Arm machine (2 cores, 12 GB memory) is more than HighSaber needs. Oracle may take back machines that stay idle, so keep a copy of the data.

1. Create an Ampere A1 machine with Ubuntu. Leave its firewall as it is: no port has to be opened.
2. On it, install [Docker](https://docs.docker.com/engine/install/ubuntu/) and [Tailscale](https://tailscale.com/kb/1031/install-linux).
3. Get the code and start it:
   ```
   git clone https://github.com/trail-b1az3r/highsaber && cd highsaber
   echo "HIGHSABER_ADMIN_KEY=$(openssl rand -hex 16)" > .env
   sudo docker compose up -d --build
   sudo tailscale funnel --bg 7490
   ```
4. Open the address it prints, choose Link headset, and use the key from `.env`.

For the model on your PC, add `HIGHSABER_COACH=http://100.x.y.z:11434` and `HIGHSABER_MODEL=highsaber-coach` to `.env` and run `sudo docker compose up -d` again.

Update: `git pull && sudo docker compose up -d --build`. Back up: `sudo docker compose cp highsaber:/data backup`.
