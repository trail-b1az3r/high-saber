// Says whether a mail looks like spam or a scam, and why. Each sign adds to one of the two; one sign alone is rarely enough.

export const ENOUGH = 5;
/** Names that scammers like to use, with the domains that may use them. */
const BRANDS = {
  paypal: ['paypal.com'], amazon: ['amazon.com', 'amazon.co.uk', 'amazon.de', 'amazon.ca', 'amazonses.com'], apple: ['apple.com', 'icloud.com'], icloud: ['apple.com', 'icloud.com'], microsoft: ['microsoft.com', 'live.com', 'outlook.com', 'microsoftonline.com', 'office.com', 'office365.com'],
  outlook: ['microsoft.com', 'outlook.com'], netflix: ['netflix.com'], google: ['google.com', 'youtube.com', 'withgoogle.com', 'googlemail.com'], facebook: ['facebook.com', 'facebookmail.com', 'meta.com'], instagram: ['instagram.com', 'facebookmail.com'], whatsapp: ['whatsapp.com'],
  coinbase: ['coinbase.com'], binance: ['binance.com'], metamask: ['metamask.io', 'consensys.io'], steam: ['steampowered.com', 'steamcommunity.com', 'valvesoftware.com'], discord: ['discord.com', 'discordapp.com'], docusign: ['docusign.com', 'docusign.net'], dhl: ['dhl.com', 'dhl.de'],
  fedex: ['fedex.com'], usps: ['usps.com', 'usps.gov'], ups: ['ups.com'], cloudflare: ['cloudflare.com'], github: ['github.com'], anthropic: ['anthropic.com', 'claude.ai', 'claude.com'], huggingface: ['huggingface.co'], 'hugging face': ['huggingface.co'], 'wells fargo': ['wellsfargo.com'], chase: ['chase.com'], 'bank of america': ['bankofamerica.com'], norton: ['norton.com', 'nortonlifelock.com'], mcafee: ['mcafee.com'], geek: ['geeksquad.com', 'bestbuy.com'],
};
export const brandNames = Object.keys(BRANDS);
const SHORT = /^(bit\.ly|tinyurl\.com|t\.co|goo\.gl|is\.gd|cutt\.ly|rebrand\.ly|ow\.ly|shorturl\.at|rb\.gy|tiny\.cc|s\.id)$/;
const DANGEROUS = /\.(exe|scr|com|bat|cmd|ps1|vbs|vbe|js|jse|wsf|hta|lnk|iso|img|msi|jar|docm|xlsm|pptm|html?|svg|one)$/i;

const CONFIRM = 'Asks you to confirm account details', HURRY = 'Puts you under time pressure';
/** What scams ask for or threaten with: [sign, points, words]. */
const SCAM = [
  ['Asks for gift cards', 4, /\b(gift ?cards?|itunes cards?|google play cards?|steam cards?)\b[^.]{0,120}\b(buy|purchase|send|scratch|code|codes|photo)\b|\b(buy|purchase|send)\b[^.]{0,80}\bgift ?cards?\b/i],
  ['Asks for a recovery phrase or private key', 5, /\b(enter|confirm|verify|validate|provide|sync|import|send)\b[^.]{0,80}\b(seed|recovery|secret|mnemonic) phrase\b|\b(seed|recovery|secret) phrase\b[^.]{0,80}\b(enter|confirm|verify|validate|provide|required)\b/i],
  ['Asks for money in crypto', 3, /\b(send|transfer|deposit|pay)\b[^.]{0,80}\b(bitcoin|btc|usdt|ethereum|eth|monero|crypto)\b/i],
  ['Says that you were recorded', 5, /\b(recorded|filmed|video of|footage of) you\b[^]{0,400}\b(pay|bitcoin|btc|contacts)\b|\b(your (webcam|camera))\b[^]{0,400}\b(pay|bitcoin|btc)\b/i],
  ['Promises an inheritance or a prize', 4, /\b(next of kin|unclaimed (funds?|inheritance)|beneficiary of|inheritance (funds?|of)|you(?:'ve| have) (?:been selected|won)\b[^.]{0,60}\b(lottery|prize|reward|gift|\$|€|£)|lottery (winner|winnings)|million (us )?dollars)\b/i],
  ['Threatens to close an account', 3, /\b(account|mailbox|wallet|profile|subscription)\b[^.]{0,60}\b(suspended|limited|restricted|locked|terminated|deactivated|closed|on hold)\b/i],
  [CONFIRM, 2, /\b(verify|confirm|update|validate|re-?activate)\b[^.]{0,40}\b(your )?(account|identity|payment|billing|password|details|information|wallet|mailbox)\b/i],
  [HURRY, 1, /\b(within (the next )?\d+ (hours?|minutes?)|immediately|act now|urgent(ly)?|final (notice|warning)|last (chance|warning)|expires? (today|soon|in \d+))\b/i],
  ['Asks for a password or card number', 3, /\b(send|reply with|enter|provide|give)\b[^.]{0,60}\b(password|passcode|pin|cvv|card number|social security|ssn|one[- ]time code|verification code)\b/i],
  ['Wants you to call about a charge', 3, /\b(charged|debited|renew(ed|al)|invoice|order|subscription)\b[^]{0,400}\b(call|contact)\b[^.]{0,60}(\+?\d[\d\s().-]{8,}\d)/i],
  ['Asks for a program that controls your PC', 4, /\b(anydesk|teamviewer|ultraviewer|quick ?assist|rustdesk)\b/i],
  ['Wants money moved in secret', 4, /\b(wire transfer|bank transfer|change (of|in) bank details|new bank (account|details))\b[^]{0,300}\b(confidential|discreet|do not (tell|call)|asap|today|urgent)\b/i],
];
const SPAM = [
  ['Sells website traffic or links', 4, /\b(backlinks?|guest post|seo (services?|audit|package|expert)|rank(ing)? (your|on) (website|site|google)|increase (your )?(traffic|sales|followers)|web ?design services?)\b/i],
  ['Advertises pills or gambling', 4, /\b(viagra|cialis|pharmacy|weight ?loss|keto|cbd gummies|casino|free spins|sports ?betting|jackpot)\b/i],
  ['Promises easy money', 4, /\b(earn|make)\b[^.]{0,30}[$€£]?\d[\d,.]*k?[^.]{0,30}\b(per|a|every) (day|week|month|hour)\b|\b(passive income|work from home|guaranteed (returns?|profits?)|double your (money|investment))\b/i],
  ['Offers a loan or credit nobody asked for', 3, /\b(pre-?approved|instant loan|business (loan|funding)|low interest|credit repair)\b/i],
  ['Presses you to buy', 2, /\b(limited[- ]time offer|exclusive (deal|offer)|\d{2}% off|buy now|order now|100% free|risk[- ]free|no obligation|click here)\b/i],
];

export const hostOf = link => { try { return new URL(link).hostname.toLowerCase().replace(/^www\./, ''); } catch { return ''; } };
const within = (host, domain) => host === domain || host.endsWith('.' + domain);
/** The part of a name that somebody registered, near enough: example.co.uk of mail.example.co.uk */
export const domainOf = host => { const parts = host.split('.'); return parts.slice(parts.length > 2 && parts.at(-1).length === 2 && parts.at(-2).length <= 3 ? -3 : -2).join('.'); };

/** `&amp;` and the like. */
export const plainOf = text => text.replace(/&(?:#(\d+)|#x([0-9a-f]+)|(amp|lt|gt|quot|apos|nbsp));/gi, (_, ten, sixteen, name) => name ? { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: ' ' }[name.toLowerCase()] : String.fromCodePoint(Math.min(0x10ffff, parseInt(ten ?? sixteen, ten ? 10 : 16)) || 32));
/** What an HTML mail says, without its marks. */
export const textOf = html => plainOf(html.replace(/<(style|script|head|title)\b[^]*?<\/\1\s*>/gi, ' ').replace(/<!--[^]*?-->/g, '').replace(/<(br|\/p|\/div|\/tr|\/h\d|\/li)\b[^>]*>/gi, '\n').replace(/<[^>]*>/g, '')).replace(/[ \t\u00a0\u200b\u200c\u200d\ufeff]+/g, ' ').replace(/ ?\n ?/g, '\n').replace(/\n{3,}/g, '\n\n').trim();
/** Its links, each with the words it is under. */
export function linksOf(html, text) {
  const links = [...html.matchAll(/<a\b[^>]*?\bhref\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+))[^>]*>([^]*?)<\/a\s*>/gi)].map(m => ({ to: plainOf(m[1] ?? m[2] ?? m[3]).trim(), words: textOf(m[4]) }));
  for (const [link] of text.matchAll(/https?:\/\/[^\s<>"')\]]+/gi)) links.push({ to: link, words: link });
  return links.filter((l, i) => /^https?:/i.test(l.to) && links.findIndex(o => o.to === l.to) === i).slice(0, 200);
}

/** Whether a sender's name is that of the domain it comes from: Last.fm of last.fm, Anthropic Support of mail.anthropic.com. */
const namesItself = (name, from) => {
  const plain = v => v.toLowerCase().replace(/[^\p{L}\p{N}]/gu, ''), own = domainOf(from), said = plain(name.replace(/\b(team|support|security|accounts?|no-?reply|notifications?|alerts?|inc|llc|ltd|gmbh)\b\.?/gi, ''));
  return said.length > 2 && (said === plain(own) || said === plain(own.split('.')[0]));
};
/** What is sent to a new address, so that nobody signs up with one of somebody else. */
const SIGN_UP = /\b(confirm|verify|verification|validate)\b[^.]{0,40}\be-?mail\b|\be-?mail\b[^.]{0,40}\b(confirmation|verification)\b/i;

/** `known`: what the owner said about this sender before, 'inbox', 'spam' or 'scam'. `fine`: the sender is who they say, and nothing speaks against the mail. */
export function judge(mail, known) {
  const text = `${mail.subject}\n${mail.text || textOf(mail.html)}`.slice(0, 60_000), links = linksOf(mail.html, mail.text), from = (mail.address.split('@')[1] ?? '').toLowerCase(), checks = mail.checks ?? {};
  const signs = { scam: [], spam: [] }, add = (kind, why, points) => signs[kind].push({ why, points });
  // Anybody can write a known address into a mail, so it only counts if the checks say that it's real
  const real = checks.dmarc === 'pass' || checks.dkim === 'pass';
  if (known === 'inbox' && real) return { folder: 'inbox', scam: 0, spam: 0, signs: [], fine: true };
  if (known === 'spam' || known === 'scam') add(known, `You marked this sender as ${known} before`, ENOUGH);

  if (checks.dmarc === 'fail') add('scam', 'The sender\'s domain says that this mail isn\'t theirs', 3);
  else if (checks.spf && checks.spf !== 'pass' && checks.dkim !== 'pass') add('scam', 'Nothing proves who sent it', 1);
  const claims = brandNames.filter(b => new RegExp(`\\b${b}\\b`, 'i').test(mail.name));
  if (from && claims.some(b => !BRANDS[b].some(d => within(from, d)))) add('scam', `Calls itself "${mail.name}", but comes from ${from}`, 4);
  const inName = /[\w.+-]+@([\w-]+\.[\w.-]+)/.exec(mail.name)?.[1].toLowerCase();
  if (inName && domainOf(inName) !== domainOf(from)) add('scam', 'Has another address in its name than the one it comes from', 4);
  const back = (mail.replyTo ?? '').split('@')[1]?.toLowerCase();
  if (back && !mail.list && domainOf(back) !== domainOf(from)) add('scam', `Answers would go to ${back}, not ${from}`, 2);

  const seen = new Set(), once = (why, points) => { if (!seen.has(why)) { seen.add(why); add('scam', why, points); } };
  for (const { to, words } of links) {
    const host = hostOf(to), shown = /^(?:https?:\/\/)?((?:[\w-]+\.)+[a-z]{2,})(?:[/?#:]\S*)?$/i.exec(words.trim())?.[1].toLowerCase();
    if (shown && !mail.list && domainOf(shown) !== domainOf(host)) once(`A link shows ${shown}, but leads to ${host}`, 4);
    if (/(^|\.)xn--/.test(host)) once('A link uses letters that only look like the usual ones', 3);
    if (/^(\d+\.){3}\d+$|^\[/.test(host)) once('A link leads to a bare number address', 3);
    const fake = brandNames.find(b => b.length > 4 && !b.includes(' ') && host.replace(/[^a-z0-9.]/g, '').replace(/0/g, 'o').replace(/1/g, 'l').includes(b) && !BRANDS[b].some(d => within(host, d)) && domainOf(host) !== domainOf(from));
    if (fake) once(`A link to ${host} pretends to be ${fake}`, 4);
    if (SHORT.test(host)) once('A shortened link hides where it leads', 1);
  }
  const danger = mail.files.find(f => DANGEROUS.test(f.name));
  if (danger) add('scam', `The file ${danger.name} could run something on your PC`, 3);
  for (const [why, points, words] of SCAM) if (words.test(text)) add('scam', why, points);
  for (const [why, points, words] of SPAM) if (words.test(text)) add('spam', why, points);
  if (mail.subject.length > 12 && mail.subject === mail.subject.toUpperCase() && /[A-Z]{6}/.test(mail.subject.replace(/\W/g, ''))) add('spam', 'The subject is all capitals', 1);
  if ((text.match(/!/g) ?? []).length > 8) add('spam', 'Full of exclamation marks', 1);
  if (mail.text.length + mail.html.length > 0 && textOf(mail.html || mail.text).length < 40 && /<img\b/i.test(mail.html)) add('spam', 'Only a picture, so that filters can\'t read it', 2);
  // Every service asks to confirm an address, or sends a link that ends soon. That alone says nothing when it's proven who sent it
  const itself = checks.dmarc === 'pass' && namesItself(mail.name, from), usual = s => s.why === CONFIRM || s.why === HURRY;
  if ((itself || checks.dmarc === 'pass' && SIGN_UP.test(text)) && signs.scam.every(usual)) signs.scam = [];
  return { ...settle(signs), fine: itself && !signs.scam.length && !signs.spam.length };
}

/** Which folder the signs add up to. */
export function settle({ scam, spam }) {
  const sum = list => list.reduce((all, s) => all + s.points, 0), a = sum(scam), b = sum(spam);
  return { folder: a >= ENOUGH ? 'scam' : b >= ENOUGH || b >= 3 && a + b >= ENOUGH ? 'spam' : 'inbox', scam: a, spam: b, signs: [...scam, ...spam].sort((x, y) => y.points - x.points).map(s => s.why) };
}
