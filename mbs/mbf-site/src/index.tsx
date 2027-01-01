import ReactDOM from 'react-dom/client';
import './css/index.css';
import App from './App';
import reportWebVitals from './reportWebVitals';
import '@fontsource/roboto/300.css';
import '@fontsource/roboto/400.css';
import '@fontsource/roboto/500.css';
import '@fontsource/roboto/700.css';

import { updateBackgroundVisibility } from "./AnimatedBackground";

// MBS: where the source of this changed version is, and that of the original
export const SourceUrl: string = "https://github.com/trail-b1az3r/high-saber/tree/main/mbs";
// The page of all mods MBS can install, where people also ask for new ones
export const ModsUrl: string = "https://mods.mbs.highsaber.ing/";
export const OriginalUrl: string = "https://github.com/Lauriethefish/ModsBeforeFriday";

const root = ReactDOM.createRoot(
  document.getElementById('root') as HTMLElement
);
root.render(
  <App />
);

updateBackgroundVisibility();

// If you want to start measuring performance in your app, pass a function
// to log results (for example: reportWebVitals(console.log))
// or send to an analytics endpoint. Learn more: https://bit.ly/CRA-vitals
reportWebVitals();
