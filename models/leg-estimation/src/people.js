// How people move, measured from recordings of real people: what the rest of a body does while its head and hands are somewhere.
// The recordings are about 300 of boxing, sword play, dancing, reaching, throwing and stepping from mocap.cs.cmu.edu, which are free to use,
// and about 350 dances by 24 people from AIST++ (Google, CC BY 4.0, google.github.io/aistplusplus_dataset; the dances are from the AIST Dance Video Database).
// "The data used in this project was obtained from mocap.cs.cmu.edu. The database was created with funding from NSF EIA-0196217."
// Only these numbers come from them: straight lines through all moments (least squares). Lengths are shares of how high the eyes are, seen from the way the player looks.

/** What is known, for each moment. The hands are where they are from the neck, now (left, right) and on average around that moment (…Slow). */
export const KNOWN = ['one', 'low', 'tiltX', 'tiltZ', 'nod', 'look', 'leftX', 'leftY', 'leftZ', 'rightX', 'rightY', 'rightZ', 'leftSlowX', 'leftSlowY', 'leftSlowZ', 'rightSlowX', 'rightSlowY', 'rightSlowZ', 'shiftX', 'shiftZ', 'speedX', 'speedZ', 'lowLow', 'lowTilt', 'lookSlow', 'wayX', 'wayZ'];

/** What the body does, each with a number for all of the above: where hips and feet are from the neck, how far hips and chest are turned and tilted, how much the back is bent. */
export const BODY = {
  hipsX: [0, 0, -.087, 0, 0, -.013, .083, -.015, -.053, .083, .015, .053, .066, .014, -.088, .066, -.014, .088, -.084, 0, .014, 0, 0, 0, 0, .007, 0],
  hipsZ: [-.056, -.195, 0, -.033, .056, 0, -.005, -.003, .018, .005, -.003, .018, .005, -.012, .132, -.005, -.012, .132, 0, -.013, 0, .008, -.061, -.098, 0, 0, -.021],
  back: [.966, -.118, 0, .004, .011, 0, -.001, -.016, -.015, .001, -.016, -.015, .006, -.018, .04, -.006, -.018, .04, 0, -.023, 0, .005, .085, .044, 0, 0, .007],
  hipsTurn: [0, 0, -.141, 0, 0, .268, -.066, -.292, .789, -.066, .292, -.789, -.036, -.291, 1.214, -.036, .291, -1.214, .113, 0, -.009, 0, 0, 0, .042, .035, 0],
  chestTurn: [0, 0, -.143, 0, 0, .407, .128, -.199, 1.084, .128, .199, -1.084, -.044, -.183, .88, -.044, .183, -.88, .429, 0, -.002, 0, 0, 0, -.002, -.033, 0],
  hipsTiltX: [0, 0, .042, 0, 0, .002, -.114, .055, .099, -.114, -.055, -.099, -.115, -.021, .1, -.115, .021, -.1, .031, 0, -.013, 0, 0, 0, .003, -.006, 0],
  hipsTiltZ: [.023, -.065, 0, -.021, -.033, 0, .035, -.073, -.182, -.035, -.073, -.182, -.035, -.06, -.005, .035, -.06, -.005, 0, -.18, 0, .029, .32, 1.02, 0, 0, .062],
  chestTiltX: [0, 0, .383, 0, 0, .043, -.213, .074, .184, -.213, -.074, -.184, -.172, .006, .202, -.172, -.006, -.202, .294, 0, -.053, 0, 0, 0, -.002, .035, 0],
  chestTiltZ: [.192, .85, 0, .108, -.14, 0, .054, -.003, .125, -.054, -.003, .125, -.013, .028, -.563, .013, .028, -.563, 0, .165, 0, -.062, .174, .375, 0, 0, .061],
  feetX: [0, 0, -.087, 0, 0, -.004, .085, -.02, -.08, .085, .02, .08, .065, .01, -.092, .065, -.01, .092, -.128, 0, .015, 0, 0, 0, .001, .012, 0],
  feetZ: [-.076, .02, 0, -.018, .052, 0, -.021, .001, .062, .021, .001, .062, .024, -.014, .071, -.024, -.014, .071, 0, .054, 0, .015, .308, -.374, 0, 0, -.035],
  apartX: [.173, .111, 0, -.031, -.03, 0, .031, -.017, -.012, -.031, -.017, -.012, -.01, .035, .065, .01, .035, .065, 0, .102, 0, -.032, .233, -.043, 0, 0, .013],
  apartZ: [0, 0, .069, 0, 0, .008, .037, .101, .065, .037, -.101, -.065, .061, .07, -.412, .061, -.07, .412, -.058, 0, .102, 0, 0, 0, -.029, -.025, 0],
  leftTurn: [.039, -.331, -.087, -.054, -.065, .154, -.142, -.251, .636, -.15, .323, -.661, -.061, -.227, 1.166, -.215, .4, -1.368, -.159, .405, -.018, -.002, -1.122, .317, .092, -.007, -.041],
  rightTurn: [-.039, .331, -.087, .054, .065, .154, -.15, -.323, .661, -.142, .251, -.636, -.215, -.4, 1.368, -.061, .227, -1.166, -.159, -.405, -.018, .002, 1.122, -.317, .092, -.007, .041],
};

/** Where an elbow points, from where the hand is from the shoulder [outwards, up, ahead] in arm's lengths: 1, x, y, z, xx, yy, zz, xy, xz, yz. */
export const ELBOW = [[.31, -.22, .3, .35, -.17, .05, -.06, .69, .33, -.09], [-.44, -.14, -.07, -.56, -.3, .43, .3, -.28, .24, .43], [-.55, -.13, .47, .34, .36, .07, .36, .12, -.61, .32]];

/** A step of some metres: how long it takes, how high the foot and its heel come. */
export const step = far => ({ lasts: Math.min(.5, .24 + .36 * far), up: .022 + .07 * far, heel: Math.min(.6, .2 + .65 * far), toes: Math.min(.15, .01 + .2 * far) });
