// TextMeshPro text. The game lays out its letters while it runs, so a bundle has the text, its font and its box, but no shape:
// this lays them out the way TextMeshPro does and gives its shader the corners it expects.

import { lightOf } from './math.js';

const LEFT = 1, CENTER = 2, RIGHT = 4, JUSTIFIED = 8, FLUSH = 16, GEOMETRY = 32;
const TOP = 256, MIDDLE = 512, BOTTOM = 1024, BASELINE = 2048, MIDLINE = 4096, CAPLINE = 8192;

/** Whether a MonoBehaviour is TextMeshPro text: it has text and a font. */
export const isText = part => part && typeof part.m_text === 'string' && part.m_fontAsset;

/** Rich text without its tags. <br> starts a new line. */
function plain(text, rich) {
  if (!rich) return text;
  return text.replace(/<br\s*\/?>/gi, '\n').replace(/<[^<>]{1,64}>/g, '');
}

/** Corners, colours and atlas places for every letter. Null when the font has none of them. */
export function layOut(tmp, rect, font) {
  const face = font.m_FaceInfo, size = tmp.m_enableAutoSizing ? tmp.m_fontSizeMax || tmp.m_fontSize : tmp.m_fontSize;
  // TextMeshPro in the world counts a tenth of a unit for a point
  const scale = size / (face.m_PointSize || 1) * (face.m_Scale || 1) * (tmp.m_isOrthographic ? 1 : .1);
  const em = size * .01 * (tmp.m_isOrthographic ? 1 : .1);
  const glyphs = new Map(font.m_GlyphTable.map(g => [g.m_Index, g])), chars = new Map(font.m_CharacterTable.map(c => [c.m_Unicode, glyphs.get(c.m_GlyphIndex)]));
  const W = font.m_AtlasWidth || 1, H = font.m_AtlasHeight || 1, pad = (font.m_AtlasPadding ?? 4) * .5;
  const width = rect ? rect.m_SizeDelta.x : 20, height = rect ? rect.m_SizeDelta.y : 5, pivot = rect ? [rect.m_Pivot.x, rect.m_Pivot.y] : [.5, .5];
  const margin = tmp.m_margin ?? { x: 0, y: 0, z: 0, w: 0 }, left = -pivot[0] * width + margin.x, right = (1 - pivot[0]) * width - margin.z, top = (1 - pivot[1]) * height - margin.y, bottom = -pivot[1] * height + margin.w;
  const spacing = (tmp.m_characterSpacing ?? 0) * em, wordSpacing = (tmp.m_wordSpacing ?? 0) * em, lineHeight = (face.m_LineHeight * scale) + (tmp.m_lineSpacing ?? 0) * em;
  const advance = ch => { const g = chars.get(ch.codePointAt(0)); return g ? g.m_Metrics.m_HorizontalAdvance * scale + spacing + (ch === ' ' ? wordSpacing : 0) : 0; };

  // Lines, broken at spaces where they would be wider than the box
  const text = plain(tmp.m_text, tmp.m_isRichText !== false), lines = [];
  for (const paragraph of text.split('\n')) {
    if (!tmp.m_enableWordWrapping) { lines.push(paragraph); continue; }
    let line = '';
    for (const word of paragraph.split(/(?<= )/)) {
      const tried = line + word;
      if (line && [...tried.trimEnd()].reduce((sum, ch) => sum + advance(ch), 0) > right - left + 1e-4) { lines.push(line.trimEnd()); line = word; }
      else line = tried;
    }
    lines.push(line);
  }
  const align = tmp.m_textAlignment ?? 257, across = align & 63, down = align & 0x3F00;
  const ascent = face.m_AscentLine * scale, descent = face.m_DescentLine * scale, block = (lines.length - 1) * lineHeight + ascent - descent;
  // Where the first line sits, from where the block of lines goes in the box
  const blockTop = down & BOTTOM ? bottom + block : down & MIDDLE ? (top + bottom) / 2 + block / 2 : top;
  let baseline = blockTop - ascent;
  if (down & BASELINE) baseline = (top + bottom) / 2;
  else if (down & MIDLINE) baseline = (top + bottom) / 2 - face.m_MeanLine * scale / 2;
  else if (down & CAPLINE) baseline = (top + bottom) / 2 - face.m_CapLine * scale / 2;

  const color = tmp.m_fontColor ? [tmp.m_fontColor.r, tmp.m_fontColor.g, tmp.m_fontColor.b, tmp.m_fontColor.a] : [1, 1, 1, 1], tint = lightOf(color);
  const points = [], normals = [], colors = [], uv0 = [], uv1 = [], indices = [];
  // How sharp the shader makes the edges: without the tenth, and with the size the text is shown at
  const bold = (tmp.m_fontStyle & 1) !== 0, xScale = size / (face.m_PointSize || 1) * (face.m_Scale || 1) * Math.abs(rect?.m_LocalScale?.y ?? 1) * (bold ? -1 : 1);
  for (const line of lines) {
    const letters = [...line], lineWidth = letters.reduce((sum, ch) => sum + advance(ch), 0) - (letters.length ? spacing : 0);
    let x = across & RIGHT ? right - lineWidth : across & (CENTER | GEOMETRY) ? (left + right) / 2 - lineWidth / 2 : left;
    const gaps = letters.filter(c => c === ' ').length, stretch = across & (JUSTIFIED | FLUSH) && gaps && line !== lines.at(-1) ? (right - left - lineWidth) / gaps : 0;
    for (const ch of letters) {
      const g = chars.get(ch.codePointAt(0));
      if (!g) continue;
      const m = g.m_Metrics, r = g.m_GlyphRect;
      if (m.m_Width > 0 && m.m_Height > 0) {
        const x0 = x + (m.m_HorizontalBearingX - pad) * scale, x1 = x + (m.m_HorizontalBearingX + m.m_Width + pad) * scale;
        const y1 = baseline + (m.m_HorizontalBearingY + pad) * scale, y0 = baseline + (m.m_HorizontalBearingY - m.m_Height - pad) * scale;
        const u0 = (r.m_X - pad) / W, u1 = (r.m_X + r.m_Width + pad) / W, v0 = (r.m_Y - pad) / H, v1 = (r.m_Y + r.m_Height + pad) / H, at = points.length / 3;
        points.push(x0, y0, 0, x0, y1, 0, x1, y1, 0, x1, y0, 0);
        for (let k = 0; k < 4; k++) { normals.push(0, 0, -1); colors.push(...tint); }
        uv0.push(u0, v0, 0, xScale, u0, v1, 0, xScale, u1, v1, 0, xScale, u1, v0, 0, xScale);
        for (let k = 0; k < 4; k++) uv1.push(0, xScale);
        indices.push(at, at + 1, at + 2, at + 2, at + 3, at);
      }
      x += advance(ch) + (ch === ' ' ? stretch : 0);
    }
    baseline -= lineHeight;
  }
  if (!indices.length) return null;
  const f = list => new Float32Array(list), low = [Infinity, Infinity, 0], high = [-Infinity, -Infinity, 0];
  for (let i = 0; i < points.length; i += 3) for (let k = 0; k < 2; k++) { low[k] = Math.min(low[k], points[i + k]); high[k] = Math.max(high[k], points[i + k]); }
  return {
    count: points.length / 3,
    attributes: new Map([['in_POSITION0', { size: 3, data: f(points) }], ['in_NORMAL0', { size: 3, data: f(normals) }], ['in_COLOR0', { size: 4, data: f(colors) }], ['in_TEXCOORD0', { size: 4, data: f(uv0) }], ['in_TEXCOORD1', { size: 2, data: f(uv1) }]]),
    indices: new Uint32Array(indices),
    parts: [{ start: 0, count: indices.length }],
    box: { center: [(low[0] + high[0]) / 2, (low[1] + high[1]) / 2, 0], extent: [(high[0] - low[0]) / 2, (high[1] - low[1]) / 2, .01] },
  };
}
