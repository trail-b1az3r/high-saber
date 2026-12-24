import { mailbox } from './box.js';
import { parse } from './parse.js';

export { Box } from './box.js';
export default mailbox(parse, (env, subject, text) => env.MAIL.send({ from: env.ADDRESS, to: env.FORWARD_TO, subject, text }));
