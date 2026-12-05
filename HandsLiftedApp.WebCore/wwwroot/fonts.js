// The faces the page hands to the core (WASM cannot see system fonts). DEV ONLY: /fonts/ is mapped to C:\Windows\Fonts by
// serve.mjs, and those fonts are not redistributable. A deployed portal must serve OFL fonts (Google Fonts) from its own origin,
// which is what the fonts feature in the plan will provide.
const face = (family, file, weight, italic) => ({ family, weight, italic, url: `/fonts/${file}.ttf` });

export const FONTS = [
  face('Arial', 'arial', 400, false), face('Arial', 'arialbd', 700, false), face('Arial', 'ariali', 400, true), face('Arial', 'arialbi', 700, true),
  face('Georgia', 'georgia', 400, false), face('Georgia', 'georgiab', 700, false), face('Georgia', 'georgiai', 400, true), face('Georgia', 'georgiaz', 700, true),
  face('Segoe UI', 'segoeui', 400, false), face('Segoe UI', 'segoeuib', 700, false), face('Segoe UI', 'segoeuii', 400, true), face('Segoe UI', 'segoeuiz', 700, true),
];
