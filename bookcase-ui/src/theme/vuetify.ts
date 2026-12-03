import 'vuetify/styles';
import { createVuetify } from 'vuetify';
import {
  VAlert,
  VApp,
  VAppBar,
  VAppBarTitle,
  VAutocomplete,
  VAvatar,
  VBtn,
  VCard,
  VCardActions,
  VCardText,
  VCardTitle,
  VChip,
  VCombobox,
  VContainer,
  VDialog,
  VList,
  VListItem,
  VMain,
  VProgressCircular,
  VSelect,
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

export function createBookcaseVuetify() {
  return createVuetify({
    components: {
      VAlert,
      VApp,
      VAppBar,
      VAppBarTitle,
      VAutocomplete,
      VAvatar,
      VBtn,
      VCard,
      VCardActions,
      VCardText,
      VCardTitle,
      VChip,
      VCombobox,
      VContainer,
      VDialog,
      VList,
      VListItem,
      VMain,
      VProgressCircular,
      VSelect,
      VSwitch,
      VTextarea,
      VTextField,
    },
    theme: {
      defaultTheme: 'bookcase',
      themes: { bookcase: bookcaseTheme },
    },
  });
}
