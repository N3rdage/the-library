import { createRouter, createWebHistory, type RouterHistory } from 'vue-router';
import HomePage from './pages/HomePage.vue';
import NotFoundPage from './pages/NotFoundPage.vue';

export const routes = [
  { path: '/', name: 'home', component: HomePage },
  { path: '/:pathMatch(.*)*', name: 'not-found', component: NotFoundPage },
];

export function createBookcaseRouter(history: RouterHistory = createWebHistory(import.meta.env.BASE_URL)) {
  return createRouter({ history, routes });
}
