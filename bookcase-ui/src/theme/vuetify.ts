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
  VCardText,
  VCardTitle,
  VChip,
  VCombobox,
  VContainer,
  VDivider,
  VDialog,
  VIcon,
  VImg,
  VList,
  VListItem,
  VMain,
  VNavigationDrawer,
  VProgressCircular,
  VRating,
  VSelect,
  VSpacer,
  VSwitch,
  VTextarea,
  VTextField,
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
// dense fields and flat outlined cards.
const field = { variant: 'outlined', density: 'comfortable', color: 'primary' } as const;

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
      VCardText,
      VCardTitle,
      VChip,
      VCombobox,
      VContainer,
      VDivider,
      VDialog,
      VIcon,
      VImg,
      VList,
      VListItem,
      VMain,
      VNavigationDrawer,
      VProgressCircular,
      VRating,
      VSelect,
      VSpacer,
      VSwitch,
      VTextarea,
      VTextField,
    },
    icons: { defaultSet: 'mdi', aliases, sets: { mdi } },
    defaults: {
      VTextField: field,
      VTextarea: field,
      VSelect: field,
      VAutocomplete: field,
      VCombobox: field,
      VCard: { variant: 'outlined', elevation: 0 },
      VSwitch: { color: 'primary', inset: false },
      VAlert: { variant: 'tonal', density: 'compact' },
    },
    theme: {
      defaultTheme: 'bookcase',
      themes: { bookcase: bookcaseTheme },
    },
  });
}
