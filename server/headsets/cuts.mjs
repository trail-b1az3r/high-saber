// What isn't the headset in the models: tables, controllers, the head of a dummy. Places are from 0 to 1 across the model.
const grey = c => .3 * c[0] + .59 * c[1] + .11 * c[2];
export default {
  quest3s: { part: p => !/Icosphere__0|Touch|battery|checker/.test(p.name) || p.corners.length > 1000 && p.name === 'Icosphere__0', crumbs: 60 },
  questpro: { crumbs: 400 },
  vivepro: { part: p => !['light', 'material'].includes(p.name) },
  vivepro2: { part: p => !['light', 'material'].includes(p.name) },
  // A scan on the head of a dummy: what is pale is the head, and what is low the stand with the controllers
  index: { crumbs: 1500, keep: ([x, y, z], c) => z > .77 ? y > .4 : y > (z < .33 ? .48 : .3) && grey(c) < .27, paint: (c, [x, y, z]) => { const g = Math.min(z > .8 ? .055 : .16, grey(c) * .55); return [g, g, g * 1.03]; } },
};
