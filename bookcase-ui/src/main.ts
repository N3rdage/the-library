import { createApp } from 'vue';
import { createPinia } from 'pinia';
import App from './App.vue';
import { createBookcaseRouter } from './router';
import { useSessionStore } from './stores/session';
import { cssCustomProperties } from './theme/tokens';
import { createBookcaseVuetify } from './theme/vuetify';
import '@fontsource/roboto/latin-400.css';
import '@fontsource/roboto/latin-500.css';
import '@fontsource/roboto/latin-700.css';
import './theme/base.css';

for (const [name, value] of Object.entries(cssCustomProperties())) {
  document.documentElement.style.setProperty(name, value);
}

const pinia = createPinia();

createApp(App).use(pinia).use(createBookcaseRouter()).use(createBookcaseVuetify()).mount('#app');

void useSessionStore(pinia).load();
