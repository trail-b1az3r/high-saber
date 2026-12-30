import { mailbox } from './pages.js';
import picture from './me.gif';

export { Box } from './box.js';
export default mailbox((env, subject, text) => env.MAIL.send({ from: env.ADDRESS, to: env.FORWARD_TO, subject, text }), picture);
