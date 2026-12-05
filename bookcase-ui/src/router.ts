import { createRouter, createWebHistory, type RouterHistory } from 'vue-router';
import AddBookPage from './pages/AddBookPage.vue';
import BookDetailPage from './pages/BookDetailPage.vue';
import BookshopPage from './pages/BookshopPage.vue';
import HomePage from './pages/HomePage.vue';
import LibraryPage from './pages/LibraryPage.vue';
import NotFoundPage from './pages/NotFoundPage.vue';
import SeriesListPage from './pages/SeriesListPage.vue';
import WishlistPage from './pages/WishlistPage.vue';

export const routes = [
  { path: '/', name: 'home', component: HomePage },
  { path: '/add', name: 'add', component: AddBookPage },
  { path: '/books/:id(\\d+)', name: 'book-detail', component: BookDetailPage, props: true },
  { path: '/library', name: 'library', component: LibraryPage },
  { path: '/bookshop', name: 'bookshop', component: BookshopPage },
  { path: '/series', name: 'series', component: SeriesListPage },
  { path: '/wishlist', name: 'wishlist', component: WishlistPage },
  { path: '/:pathMatch(.*)*', name: 'not-found', component: NotFoundPage },
];

export function createBookcaseRouter(history: RouterHistory = createWebHistory(import.meta.env.BASE_URL)) {
  return createRouter({ history, routes });
}
