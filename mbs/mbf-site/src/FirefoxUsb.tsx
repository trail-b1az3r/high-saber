// MBS: Firefox has no WebUSB of its own. The extension awawausb adds it, with a small program that does the talking to USB devices.

import { AdbCommand, packetListeners } from "@yume-chan/adb";

const EXTENSION = "https://github.com/ArcaneNibble/awawausb";

// The extension and its program send each other JSON messages of at most 1 MiB, with the data as base64, which makes it a third bigger.
// ADB packets are normally up to 1 MiB too, so they wouldn't fit. Android 7 used this size.
const MAX_PAYLOAD = 256 * 1024;

/// Makes both sides of the next connection keep to packets that fit through the extension. Goes after `installLoggers`, whose log it keeps.
export function limitPacketSize() {
  const { onPacketRead, onPacketWritten } = packetListeners;
  // Each side says in arg1 of its first packet how much it can take. The listeners get that packet before it is used
  packetListeners.onPacketRead = packet => {
    if(packet.command === AdbCommand.Connect) packet.arg1 = Math.min(packet.arg1, MAX_PAYLOAD);
    onPacketRead?.(packet);
  };
  packetListeners.onPacketWritten = packet => {
    if(packet.command === AdbCommand.Connect) packet.arg1 = Math.min(packet.arg1, MAX_PAYLOAD);
    onPacketWritten?.(packet);
  };
}

/// How to get WebUSB in Firefox
export function FirefoxSetup() {
  return <>
    <p>Firefox can't talk to your Quest on its own. The free extension <a href={EXTENSION} target="_blank" rel="noopener noreferrer">awawausb</a> adds that. HighSaber didn't make it.</p>
    <ol>
      <li>Open its <a href={`${EXTENSION}/releases/latest`} target="_blank" rel="noopener noreferrer">newest release</a> and click the <code>.xpi</code> file to add it to Firefox.</li>
      <li>From the same page, download the ZIP file with its helper program and unzip all of it.</li>
      <li>Run <code>install.bat</code> on Windows, or <code>./install.sh</code> in a terminal on Mac and Linux.</li>
      <li>Restart Firefox and open this page again.</li>
    </ol>
  </>
}

/// Shown when no headset was chosen. The extension doesn't tell the page why
export function FirefoxNoDevice() {
  return <>
    <p>If you closed the window that asks for permission, try again and click OK in it. If no window opened, check that:</p>
    <ul>
      <li>your Quest is plugged in, turned on, and has USB debugging on</li>
      <li>the helper program of awawausb is installed. The extension needs both parts, and Firefox has to be restarted afterwards</li>
    </ul>
    <p>To see what the extension can find, click its icon in Firefox and then "List devices".</p>
    <p>You can get the helper program from the extension's <a href={`${EXTENSION}/releases/latest`} target="_blank" rel="noopener noreferrer">newest release</a>. Unzip all of it, then run <code>install.bat</code> on Windows, or <code>./install.sh</code> on Mac and Linux.</p>
  </>
}
