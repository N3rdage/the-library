import 'vuetify/styles';
import { createVuetify } from 'vuetify';
import { aliases, mdi } from 'vuetify/iconsets/mdi-svg';
import {
  VAlert,
  VApp,
  VAppBar,
  VAppBarNavIcon,
  VAppBarTitle,
  VAutocomplete,
  VAvatar,
  VBtn,
  VBtnToggle,
  VCard,
  VCardActions,
  VCardSubtitle,
  VCardText,
  VCardTitle,
  VCheckbox,
  VChip,
  VChipGroup,
  VCol,
  VCombobox,
  VContainer,
  VDefaultsProvider,
  VDivider,
  VDialog,
  VExpansionPanel,
  VExpansionPanelText,
  VExpansionPanelTitle,
  VExpansionPanels,
  VFooter,
  VIcon,
  VImg,
  VList,
  VListItem,
  VMain,
  VMenu,
  VNavigationDrawer,
  VProgressCircular,
  VProgressLinear,
  VRadio,
  VRadioGroup,
  VRating,
  VRow,
  VSheet,
  VSelect,
  VSpacer,
  VSwitch,
  VTab,
  VTabs,
  VTextarea,
  VTextField,
  VVirtualScroll,
} from 'vuetify/components';
import { palette } from './tokens';

// Components are registered one by one, as pages use them, so the bundle
// carries only those.
export const bookcaseTheme = {
  dark: false,
  colors: {
    primary: palette.leather,
    'on-primary': palette.parchment,
    secondary: palette.brass,
    'on-secondary': palette.ink,
    tertiary: palette.greenLeather,
    'on-tertiary': palette.parchment,
    background: palette.parchment,
    'on-background': palette.ink,
    surface: palette.agedParchment,
    'on-surface': palette.ink,
    appbar: palette.espresso,
    'on-appbar': palette.agedParchment,
    success: palette.success,
    info: palette.info,
    warning: palette.warning,
    'on-warning': palette.parchment,
    error: palette.error,
  },
};

// Fields, cards and alerts look as they do in the Blazor app: outlined,
// dense fields, and cards as raised panels on the aged-parchment surface
// (the display pages' MudPaper Elevation="1"), with a card inside a card
// outlined.
const field = { variant: 'outlined', density: 'comfortable', color: 'primary' } as const;
const outlinedCard = { variant: 'outlined', elevation: 0 } as const;

// The form pages (Add, Bulk add) are outlined sections in the Blazor app, not
// panels. They wrap their content in a v-defaults-provider with these.
export const formPageDefaults = { VCard: outlinedCard };

export function createBookcaseVuetify() {
  return createVuetify({
    components: {
      VAlert,
      VApp,
      VAppBar,
      VAppBarNavIcon,
      VAppBarTitle,
      VAutocomplete,
      VAvatar,
      VBtn,
      VBtnToggle,
      VCard,
      VCardActions,
      VCardSubtitle,
      VCardText,
      VCardTitle,
      VCheckbox,
      VChip,
      VChipGroup,
      VCol,
      VCombobox,
      VContainer,
      VDefaultsProvider,
      VDivider,
      VDialog,
      VExpansionPanel,
      VExpansionPanelText,
      VExpansionPanelTitle,
      VExpansionPanels,
      VFooter,
      VIcon,
      VImg,
      VList,
      VListItem,
      VMain,
      VMenu,
      VNavigationDrawer,
      VProgressCircular,
      VProgressLinear,
      VRadio,
      VRadioGroup,
      VRating,
      VRow,
      VSheet,
      VSelect,
      VSpacer,
      VSwitch,
      VTab,
      VTabs,
      VTextarea,
      VTextField,
      VVirtualScroll,
    },
    icons: { defaultSet: 'mdi', aliases, sets: { mdi } },
    defaults: {
      VTextField: field,
      VTextarea: field,
      VSelect: field,
      VAutocomplete: field,
      VCombobox: field,
      VCard: { variant: 'elevated', elevation: 1, VCard: outlinedCard },
      // A dialog's card is a flat surface-coloured one, so the page does not
      // show through it and it casts no panel shadow inside the overlay. Cards
      // inside that card are outlined, as on a page.
      VDialog: { VCard: { variant: 'flat', color: 'surface', elevation: 0, VCard: { ...outlinedCard, color: undefined } } },
      VSwitch: { color: 'primary', inset: false },
      VAlert: { variant: 'tonal', density: 'compact' },
    },
    theme: {
      defaultTheme: 'bookcase',
      themes: { bookcase: bookcaseTheme },
    },
  });
}
