#!/usr/bin/env bash
# Puts the mailbox's helper on this server and starts it as a service of this user. No root needed. Run it again to update.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd) lib=$HOME/.local/lib/highsaber-mail
mkdir -p "$lib" "$HOME/.config/systemd/user"
install -m 755 "$here/mailhelper.py" "$lib/mailhelper.py"
# LM Studio's server may be stopped after a restart of the PC
start=; if [ -x "$HOME/.lmstudio/bin/lms" ]; then start="ExecStartPre=-$HOME/.lmstudio/bin/lms server start --port 1234"; fi
cat > "$HOME/.config/systemd/user/highsaber-mail.service" <<U
[Unit]
Description=Mailbox helper: sends mail, looks for scams
[Service]
$start
ExecStart=$(command -v python3) $lib/mailhelper.py run
Restart=always
RestartSec=20
UMask=0077
Nice=15
[Install]
WantedBy=default.target
U
systemctl --user daemon-reload
systemctl --user enable -q highsaber-mail
systemctl --user restart highsaber-mail
echo "Running. Connect it with: $lib/mailhelper.py setup    Then: $lib/mailhelper.py smtp"
