// How people move, measured from recordings of real people: what the rest of a body does while its head and hands are somewhere.
// The recordings are 278 of boxing, sword play, dancing, reaching, throwing and stepping from mocap.cs.cmu.edu, which are free to use.
// "The data used in this project was obtained from mocap.cs.cmu.edu. The database was created with funding from NSF EIA-0196217."
// Only these numbers come from them: straight lines through all moments (least squares). Lengths are shares of how high the eyes are, seen from the way the player looks.

/** What is known, for each moment. The hands are where they are from the neck, now (left, right) and on average around that moment (…Slow). */
export const KNOWN = ['one', 'low', 'tiltX', 'tiltZ', 'nod', 'look', 'leftX', 'leftY', 'leftZ', 'rightX', 'rightY', 'rightZ', 'leftSlowX', 'leftSlowY', 'leftSlowZ', 'rightSlowX', 'rightSlowY', 'rightSlowZ', 'shiftX', 'shiftZ', 'speedX', 'speedZ', 'lowLow', 'lowTilt', 'lookSlow', 'wayX', 'wayZ'];

/** What the body does, each with a number for all of the above: where hips and feet are from the neck, how far hips and chest are turned and tilted, how much the back is bent. */
export const BODY = {
  hipsX: [0, 0, -.071, 0, 0, -.008, .068, -.007, -.054, .068, .007, .054, .087, .019, -.109, .087, -.019, .109, -.067, 0, .009, 0, 0, 0, 0, -.004, 0],
  hipsZ: [-.062, -.225, 0, -.028, .059, 0, .005, .003, .032, -.005, .003, .032, -.024, -.022, .124, .024, -.022, .124, 0, .016, 0, .002, -.084, -.093, 0, 0, -.027],
  back: [.982, -.083, 0, .009, -.004, 0, -.001, -.005, .001, .001, -.005, .001, .007, -.01, .019, -.007, -.01, .019, 0, -.008, 0, .002, .035, .019, 0, 0, -.002],
  hipsTurn: [0, 0, -.132, 0, 0, .245, .014, -.23, .898, .014, .23, -.898, -.075, -.349, 1.182, -.075, .349, -1.182, -.157, 0, .042, 0, 0, 0, .048, .065, 0],
  chestTurn: [0, 0, -.148, 0, 0, .341, .3, -.121, 1.262, .3, .121, -1.262, -.109, -.227, .851, -.109, .227, -.851, .231, 0, .016, 0, 0, 0, -.006, .022, 0],
  hipsTiltX: [0, 0, .041, 0, 0, .015, -.101, .029, .166, -.101, -.029, -.166, -.161, -.055, .158, -.161, .055, -.158, .021, 0, 0, 0, 0, 0, .001, .024, 0],
  hipsTiltZ: [.119, .114, 0, -.022, -.11, 0, -.024, -.011, -.069, .024, -.011, -.069, -.001, -.014, -.179, .001, -.014, -.179, 0, -.122, 0, .002, .021, .762, 0, 0, .039],
  chestTiltX: [0, 0, .326, 0, 0, .022, -.21, .127, .157, -.21, -.127, -.157, -.184, .012, .199, -.184, -.012, -.199, .239, 0, -.055, 0, 0, 0, -.004, .074, 0],
  chestTiltZ: [.163, .99, 0, .09, -.116, 0, -.009, -.068, -.109, .009, -.068, -.109, .094, .066, -.353, -.094, .066, -.353, 0, .051, 0, -.029, .357, .355, 0, 0, .09],
  feetX: [0, 0, -.066, 0, 0, -.006, .064, -.012, -.068, .064, .012, .068, .083, .012, -.129, .083, -.012, .129, -.203, 0, .013, 0, 0, 0, .002, .017, 0],
  feetZ: [-.089, .003, 0, -.016, .056, 0, .002, -.007, .05, -.002, -.007, .05, -.026, -.018, .09, .026, -.018, .09, 0, .048, 0, .01, .412, -.424, 0, 0, -.034],
  apartX: [.174, .014, 0, -.022, -.042, 0, -.045, .007, .006, .045, .007, .006, .016, .027, .053, -.016, .027, .053, 0, .12, 0, -.048, .429, -.113, 0, 0, .013],
  apartZ: [0, 0, .049, 0, 0, .011, .063, .073, -.037, .063, -.073, .037, .069, .089, -.381, .069, -.089, .381, -.053, 0, .08, 0, 0, 0, -.029, -.001, 0],
  leftTurn: [.042, -.445, -.143, -.054, -.021, .118, -.098, -.205, .499, -.173, .286, -.577, -.044, -.304, 1.335, -.422, .449, -1.449, -.626, .389, .016, .03, -.908, .499, .124, .022, -.038],
  rightTurn: [-.042, .445, -.143, .054, .021, .118, -.173, -.286, .577, -.098, .205, -.499, -.422, -.449, 1.449, -.044, .304, -1.335, -.626, -.389, .016, -.03, .908, -.499, .124, .022, .038],
};

/** Where an elbow points, from where the hand is from the shoulder [outwards, up, ahead] in arm's lengths: 1, x, y, z, xx, yy, zz, xy, xz, yz. */
export const ELBOW = [[.31, -.22, .3, .35, -.17, .05, -.06, .69, .33, -.09], [-.44, -.14, -.07, -.56, -.3, .43, .3, -.28, .24, .43], [-.55, -.13, .47, .34, .36, .07, .36, .12, -.61, .32]];

/** A step of some metres: how long it takes, how high the foot and its heel come. */
export const step = far => ({ lasts: Math.min(.5, .19 + .42 * far), up: .01 + .075 * far, heel: Math.min(.6, .12 + .7 * far), toes: Math.min(.15, .01 + .2 * far) });
