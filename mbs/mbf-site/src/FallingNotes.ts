// MBS: The notes that fall in the background.
//
// `original` and the bomb are ModsBeforeFriday's. The others are drawn after custom notes seen in Vivify maps.
// They are drawings made for MBS: nothing here was taken from the maps' files, whose rights are with their authors.
//  - dealer: "WHY'S THIS DEALER?" by lestershire
//  - frost and rim: "743+Aether" by Swifter, whose map has both
//  - wish: "Get Your Wish" by nasafrasa

export type NoteKind = "original" | "dealer" | "frost" | "rim" | "wish" | "bomb";

export interface NoteLook {
	kind: NoteKind,
	// Whether it is one for the left hand. Notes without red and blue have two looks as well.
	left: boolean,
	dot: boolean
}

const KINDS: NoteKind[] = ["original", "dealer", "frost", "rim", "wish"];
const BOMB_CHANCE = 0.1;

export function pickNote(): NoteLook {
	return {
		kind: Math.random() < BOMB_CHANCE ? "bomb" : KINDS[Math.floor(Math.random() * KINDS.length)],
		left: Math.random() < 0.5,
		dot: Math.random() < 0.3
	};
}

export function createSvgNode(tag:string, attributes:any = {}){
	let svg:SVGElement = document.createElementNS("http://www.w3.org/2000/svg", tag);
	for(let attr in attributes){
		svg.setAttribute(attr === "className" ? "class" : attr, attributes[attr]);
	}
	return svg;
}

const CUBE = { x:-50, y:-50, width: 100, height: 100, rx: 20, ry: 20 };
const CHEVRON = "M -32 -36 L 0 -18 L 32 -36 L 32 -19 L 0 1 L -32 -19 Z";
const FLAT_ARROW = "M -34 -36 L 34 -36 L 0 -18 Z";

function cube(node: SVGElement, fill: string, edge: string, width: number) {
	node.appendChild(createSvgNode("rect", { ...CUBE, style: `fill: ${fill}; stroke: ${edge}; stroke-width: ${width}px` }));
}

function shape(node: SVGElement, d: string, style: string) {
	node.appendChild(createSvgNode("path", { d, style: `stroke-linejoin: round; ${style}` }));
}

function dot(node: SVGElement, r: number, style: string) {
	node.appendChild(createSvgNode("circle", { cx:0, cy:0, r, style }));
}

export function drawNote(node: SVGElement, look: NoteLook) {
	const { kind, left } = look;
	switch(kind) {
		case "original":
			node.classList.add("block");
			if(left) node.classList.add("red-block");
			node.appendChild(createSvgNode("rect", CUBE));
			node.appendChild(look.dot
				? createSvgNode("ellipse", { cx:0, cy:0, rx:20, ry:20 })
				: createSvgNode("path", { d: "M -40 -40 L 40 -40 L 40 -30 L 0 -10 L -40 -30 Z" }));
			break;
		case "dealer": {
			const [body, ink] = left ? ["#ffe100", "#000"] : ["#000", "#ffe100"];
			cube(node, body, "#ffe100", 5);
			if(look.dot) dot(node, 17, `fill: ${ink}`);
			else shape(node, CHEVRON, `fill: ${ink}`);
			break;
		}
		case "frost":
			//	Icicles below it, behind the note
			shape(node, "M -46 30 L -40 66 L -30 48 L -20 82 L -8 50 L 4 70 L 14 46 L 26 88 L 34 48 L 42 62 L 47 28 Z", "fill: #cfeeff");
			shape(node, "M -20 82 L -8 50 L -24 46 Z M 26 88 L 34 48 L 18 46 Z", "fill: #8fb9d3");
			cube(node, `url("#frost-${left ? "red" : "blue"}")`, "none", 0);
			if(look.dot) dot(node, 13, "fill: rgba(255, 255, 255, 0.35)");
			else shape(node, FLAT_ARROW, "fill: rgba(255, 255, 255, 0.35)");
			break;
		case "rim": {
			const color = left ? "#f01c1c" : "#1f7cf0";
			cube(node, "#fff", color, 11);
			if(look.dot) dot(node, 13, `fill: #fff; stroke: ${color}; stroke-width: 6px`);
			else shape(node, "M -28 -29 L 28 -29 L 0 -14 Z", `fill: #fff; stroke: ${color}; stroke-width: 6px`);
			break;
		}
		case "wish": {
			const [body, ink] = left ? ["#fff", "#000"] : ["#000", "#fff"];
			cube(node, body, "#fff", 7);
			if(look.dot) dot(node, 17, `fill: ${ink}`);
			else shape(node, FLAT_ARROW, `fill: ${ink}`);
			break;
		}
		case "bomb":
			node.classList.add("bomb");
			node.appendChild(createSvgNode("path", {
				d:"M 16.588 25.261 L 0.271 25.261 L -9.292 58.594 L -8.873 25.26 L -19.645 25.26 L -24.671 29.566 L -21.536 21.708 L -25.928 6.658 L -66.658 9.545 L -28.483 -2.096 L -31.32 -11.818 L -30.336 -12.56 L -41.991 -20.297 L -24.148 -17.223 L -17.527 -22.213 L -32.214 -56.515 L -9.796 -28.04 L -5.567 -31.228 L -2.62 -47.336 L 0.907 -33.318 L 13.827 -23.318 L 46.439 -48.293 L 21.605 -17.299 L 26.002 -13.896 L 39.033 -14.184 L 27.412 -7.903 L 24.15 2.09 L 60.606 22.849 L 21.106 11.417 L 18.779 18.547 L 25.405 33.345 L 16.652 25.066 L 16.588 25.261 Z",
			}));
			break;
	}
}
