/** Puts a recording back together that the server stores as differences, sorted by byte. The same as BsrpFile.Join. */
export function join(packed) {
  const words = packed.length >> 2, frame = 23, values = new Int32Array(words);
  let at = 0;
  for (let column = 0; column < frame; column++)
    for (let shift = 24; shift >= 0; shift -= 8)
      for (let i = column; i < words; i += frame) values[i] |= packed[at++] << shift;
  for (let i = frame; i < words; i++) values[i] += values[i - frame];
  const file = new Uint8Array(packed.length), view = new DataView(file.buffer);
  for (let i = 0; i < words; i++) view.setInt32(i * 4, values[i], true);
  file.set(packed.subarray(at), at);
  return file;
}

/** Fetches a recording and unpacks it on this device. The answer is an address the viewer can open. */
export async function openReplay(score) {
  const response = await fetch(`/api/scores/${score}/replay.packed`);
  if (!response.ok) throw new Error('This replay can\'t be loaded. Try again in a moment.');
  const bytes = new Uint8Array(await response.arrayBuffer());
  return URL.createObjectURL(new Blob([response.headers.get('X-Replay-Layout') === 'split' ? join(bytes) : bytes], { type: 'application/octet-stream' }));
}
