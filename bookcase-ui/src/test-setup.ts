// jsdom answers matchMedia against a fixed viewport, whatever window.innerWidth
// says, and Vuetify reads its breakpoints through matchMedia when it exists. The
// page tests set window.innerWidth to stand in for a phone or a desktop, so width
// queries here are answered from window.innerWidth; every other query is jsdom's.
const widthQuery = /^\(\s*(min|max)-width\s*:\s*(\d+(?:\.\d+)?)px\s*\)$/;
const jsdomMatchMedia = window.matchMedia.bind(window);

window.matchMedia = (query: string): MediaQueryList => {
  const list = jsdomMatchMedia(query);
  const width = widthQuery.exec(query.trim());
  if (width) {
    const px = Number(width[2]);
    const matches = width[1] === 'min' ? window.innerWidth >= px : window.innerWidth <= px;
    Object.defineProperty(list, 'matches', { get: () => matches });
  }
  return list;
};
