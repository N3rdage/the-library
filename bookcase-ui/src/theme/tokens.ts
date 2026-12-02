// The style guide (docs/STYLE-GUIDE.md) as one set of tokens: the palette,
// type, spacing and corner radius. The colours are the web values from
// BookTracker.Web/Theme/BookTrackerTheme.cs. vuetify.ts builds the Vuetify
// theme from these, and cssCustomProperties() exposes them to plain CSS.

export const palette = {
  leather: '#6B2737',
  parchment: '#FAF6EC',
  brass: '#B1833E',
  ink: '#2C2416',
  espresso: '#3E2723',
  agedParchment: '#F2EADB',
  fadedInk: '#6B5D4A',
  greenLeather: '#3D5A3F',
  success: '#4F6B3D',
  info: '#3A6B7A',
  warning: '#896414',
  error: '#9B3B2E',
} as const;

export const typography = {
  fontFamily: 'Roboto, Helvetica, Arial, sans-serif',
  // The root font size steps from 14px to 16px at the 768px breakpoint, so
  // rem-based sizes scale 14:16 between a phone and a tablet or desktop.
  rootFontSize: '14px',
  rootFontSizeWide: '16px',
  wideBreakpoint: '768px',
  weightRegular: 400,
  weightBold: 700,
} as const;

// The spacing rungs, in px.
export const spacing = [4, 6, 8, 12, 14, 16, 20, 24, 32] as const;

export const cornerRadius = '8px';

export function cssCustomProperties(): Record<string, string> {
  const properties: Record<string, string> = {
    '--bc-font-family': typography.fontFamily,
    '--bc-radius': cornerRadius,
  };
  for (const [name, value] of Object.entries(palette)) {
    properties[`--bc-color-${kebab(name)}`] = value;
  }
  for (const value of spacing) {
    properties[`--bc-space-${value}`] = `${value}px`;
  }
  return properties;
}

function kebab(name: string): string {
  return name.replace(/[A-Z]/g, (letter) => `-${letter.toLowerCase()}`);
}
