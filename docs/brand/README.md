# The marks of Ancorhash

Three pieces, in black on white or in white on black, and in no other
colour.

- **The mark**, [`ancorhash-mark.svg`](ancorhash-mark.svg): a hash sign with
  its middle cell taken. It is drawn on a grid of eight units: an arm is two
  units long and one thick, and the middle is four by four. It goes next to
  the name, as in the header of the site, which draws it from
  `src/Ancorhash.Web/src/components/Mark.tsx`.
- **The short form**, [`ancorhash-sigla.svg`](ancorhash-sigla.svg): an A
  with no counter, then the mark. It reads "A#". It is for the places that
  want something short, such as an avatar or the top of a README. Under 24
  pixels of height it does not hold: there the mark goes alone.
- **The name**, Ancorhash, always written in full. The short form never
  takes its place: `#` cannot be part of an address, of a handle or of the
  name of a package.

The files with `-white` in their name are the same drawings in white, for a
dark ground.

The icon of the site,
[`src/Ancorhash.Web/public/favicon.svg`](../../src/Ancorhash.Web/public/favicon.svg),
is the mark in white on a black tile, drawn again on a grid of 16 so that at
16 pixels every edge falls on a pixel: an arm is three long and two thick.
The tile keeps it readable on a light tab and on a dark one.

Leave around a mark a clear space of one arm at least. Do not outline it,
tilt it or recolour it. "A#" reads like the name of a .NET language: do not
draw it in the style of the logos of those languages, and do not let it look
like a product of Microsoft.
