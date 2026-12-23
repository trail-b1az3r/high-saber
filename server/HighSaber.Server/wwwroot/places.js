// Countries, their flags, and the units people use there.
import { h } from './ui.js';

const codes = 'AD AE AF AG AI AL AM AO AQ AR AS AT AU AW AX AZ BA BB BD BE BF BG BH BI BJ BL BM BN BO BQ BR BS BT BV BW BY BZ CA CC CD CF CG CH CI CK CL CM CN CO CR CU CV CW CX CY CZ DE DJ DK DM DO DZ EC EE EG EH ER ES ET FI FJ FK FM FO FR GA GB GD GE GF GG GH GI GL GM GN GP GQ GR GS GT GU GW GY HK HM HN HR HT HU ID IE IL IM IN IO IQ IR IS IT JE JM JO JP KE KG KH KI KM KN KP KR KW KY KZ LA LB LC LI LK LR LS LT LU LV LY MA MC MD ME MF MG MH MK ML MM MN MO MP MQ MR MS MT MU MV MW MX MY MZ NA NC NE NF NG NI NL NO NP NR NU NZ OM PA PE PF PG PH PK PL PM PN PR PS PT PW PY QA RE RO RS RU RW SA SB SC SD SE SG SH SI SJ SK SL SM SN SO SR SS ST SV SX SY SZ TC TD TF TG TH TJ TK TL TM TN TO TR TT TV TW TZ UA UG UM US UY UZ VA VC VE VG VI VN VU WF WS XK YE YT ZA ZM ZW'.split(' ');
const names = new Intl.DisplayNames('en', { type: 'region' });
export const countryName = code => { try { return names.of(code); } catch { return code; } };
export const countries = codes.map(code => [code, countryName(code)]).sort((a, b) => a[1].localeCompare(b[1]));
export const flag = (code, plain) => codes.includes(code) ? h('img.flag', { src: `flags/${code.toLowerCase()}.svg`, alt: plain ? '' : countryName(code), title: plain ? null : countryName(code), width: 21, height: 14, loading: 'lazy' }) : null;

// The visitor's: from their profile, or else from the language of their browser
let country = '';
export const setCountry = code => { country = code ?? ''; };
export const regionOf = language => { try { return new Intl.Locale(language).maximize().region ?? ''; } catch { return ''; } };
const here = () => country || regionOf(navigator.language);

const mileCountries = ['US', 'GB', 'LR', 'PR', 'GU', 'VI', 'AS', 'MP', 'UM'], jouleCountries = ['AU', 'NZ', 'ZA'];
const number = new Intl.NumberFormat('en', { maximumFractionDigits: 0 }), fine = new Intl.NumberFormat('en', { maximumFractionDigits: 1 });
const round = v => (v < 100 ? fine : number).format(v);
export const KjPerKcal = 4.184;
export const kcalText = kcal => round(kcal) + ' kcal';
export const kjText = kcal => round(kcal * KjPerKcal) + ' kJ';

export const distance = (metres, at = here()) => mileCountries.includes(at) ? { name: 'Miles', text: round(metres / 1609.344) + ' mi' } : { name: 'Kilometres', text: round(metres / 1000) + ' km' };
export const energy = (kcal, at = here()) => jouleCountries.includes(at) ? kjText(kcal) : kcalText(kcal);
/** Trips to the Moon and back: a share of the first one, then how many. */
export const moonText = trips => trips >= 1 ? trips.toFixed(2) + ' times' : trips > 0 ? new Intl.NumberFormat('en', { maximumSignificantDigits: 2 }).format(trips * 100) + '%' : '0%';
