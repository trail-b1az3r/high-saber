// Takes what is private out of a mail before it may be in the public dataset. A model says which words are private;
// the rules here come on top, so what has a fixed form goes even when the model misses it.
import { brandNames, plainOf } from './judge.js';

const KINDS = ['NAME', 'EMAIL', 'PHONE', 'ADDRESS', 'USERNAME', 'CODE', 'NUMBER', 'COMPANY', 'OTHER'];
const literal = text => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
const LONGEST = 12_000;

const RULES = [
  [/\b(?:https?|ftp):\/\/([^\s/<>"'()\]]+)[^\s<>"')\]]*/gi, (_, host) => ` [LINK ${host.replace(/^.*@/, '').replace(/:\d+$/, '').replace(/\./g, '[.]')}] `],
  [/[\p{L}\p{N}._%+-]+@[\p{L}\p{N}.-]+\.\p{L}{2,}/gu, '[EMAIL]'],
  [/\b(?:bc1|0x|[13LM](?=[1-9A-HJ-NP-Za-km-z]{25,34}\b)|T(?=[1-9A-HJ-NP-Za-km-z]{33}\b))[A-Za-z0-9]{25,62}\b/g, '[WALLET]'],
  [/\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){3,7}(?: ?[A-Z0-9]{1,3})?\b/g, '[ACCOUNT]'],
  [/\b(?:\d{1,3}\.){3}\d{1,3}\b/g, '[IP]'],
  [/\b(?:[0-9a-f]{1,4}:){4,7}[0-9a-f]{1,4}\b/gi, '[IP]'],
  [/\b\d{1,5}(?: \p{Lu}[\p{L}'.-]*){1,4} (?:Street|St|Avenue|Ave|Road|Rd|Lane|Ln|Drive|Dr|Boulevard|Blvd|Court|Ct|Way|Place|Pl|Square|Sq)\b\.?/gu, '[ADDRESS]'],
  [/(?<![\w[])\+?\(?\d(?:[\s().\/-]{0,2}\d){6,17}(?!\w)/g, '[NUMBER]'],
  [/(?<!\p{L})\d{5,}(?!\p{L})/gu, '[NUMBER]'],
  [/(?<![\w[])(?=[\w-]*\d)(?=[\w-]*[A-Za-z])[\w-]{9,}(?!\w)/g, '[CODE]'],
  [/(?<!\w)@[A-Za-z0-9_.]{3,30}\b/g, '[USERNAME]'],
  [/^([ \t>]*(?:dear|hi|hello|hey|hola|bonjour|hallo|greetings|good (?:morning|afternoon|evening))[ \t]+)(?!\[|(?:sir|madam|customer|user|friend|there|all|team|member|valued|beneficiary|client|winner|and|my)\b)[\p{L}'. -]{2,50}?(?=[ \t]*(?:[,!:;]|$))/gimu, '$1[NAME]'],
];

/** `found`: what a model called private, as { text, kind }. `own`: the owner's names and addresses, which always go. */
export function redact(text, found = [], own = []) {
  let clean = plainOf(String(text ?? '')).slice(0, LONGEST).replace(/[\u200b-\u200f\u202a-\u202e\u2060\ufeff\u00ad]/g, '');
  const cut = (what, mark) => { if (/[\p{L}\p{N}]/u.test(what)) clean = clean.replace(new RegExp(`(?<![\\p{L}\\p{N}])${literal(what).replace(/\s+/g, '\\s+')}(?![\\p{L}\\p{N}])`, 'giu'), mark); };
  // The longest first, or the address "jo@example.com" would lose only its "jo"
  for (const one of own.filter(o => o && o.length > 2).sort((a, b) => b.length - a.length)) cut(one, '[OWNER]');
  // Links and addresses go before the names in them, or those would no longer look like links
  for (const [what, mark] of RULES.slice(0, 2)) clean = clean.replace(what, mark);
  const said = found.filter(f => typeof f?.text === 'string' && f.text.trim().length > 1 && f.text.length <= 200 && !brandNames.includes(f.text.trim().toLowerCase()) && !/^\[.*\]$/.test(f.text.trim()));
  for (const { text: what, kind } of said.sort((a, b) => b.text.length - a.text.length)) cut(what.trim(), `[${KINDS.includes(kind) ? kind : 'OTHER'}]`);
  for (const [what, mark] of RULES.slice(2)) clean = clean.replace(what, mark);
  return clean.replace(/[ \t]{2,}/g, ' ').trim();
}

const FREE = /^(gmail|googlemail|outlook|hotmail|live|yahoo|icloud|proton|protonmail|aol|gmx|mail|zoho|yandex)\./;
/** One line of the public dataset. Its time is only the month, and files are only their kinds. */
export function publicLine(item, found, own) {
  const domain = (item.sender.split('@')[1] ?? '').toLowerCase(), safe = text => item.links.reduce((all, h) => all.replaceAll(h, h.replace(/\./g, '[.]')), text), clean = text => safe(redact(text, found, own));
  return {
    subject: clean(item.subject), text: clean(item.text), sender_name: clean(item.name), sender_domain: FREE.test(domain) ? domain : clean(domain), link_hosts: [...new Set(item.links)].map(h => redact(h, found, own).replace(/\./g, '[.]')),
    file_types: [...new Set(item.files.map(f => /\.([a-z0-9]{1,8})$/i.exec(f)?.[1].toLowerCase() ?? 'none'))],
    // These can quote the mail, such as a name in it
    signs: item.signs.map(s => clean(s)),
  };
}
