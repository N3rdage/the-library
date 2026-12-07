import { createRouter, createWebHistory, type RouteLocationNormalized, type RouterHistory } from 'vue-router';
import AddBookPage from './pages/AddBookPage.vue';
import AssistantPage from './pages/AssistantPage.vue';
import AuthorDetailPage from './pages/AuthorDetailPage.vue';
import AuthorsListPage from './pages/AuthorsListPage.vue';
import BookDetailPage from './pages/BookDetailPage.vue';
import BookshopPage from './pages/BookshopPage.vue';
import BulkAddPage from './pages/BulkAddPage.vue';
import DuplicateMergePage from './pages/DuplicateMergePage.vue';
import DuplicatesPage from './pages/DuplicatesPage.vue';
import HelpPage from './pages/HelpPage.vue';
import HomePage from './pages/HomePage.vue';
import LibraryPage from './pages/LibraryPage.vue';
import LoansPage from './pages/LoansPage.vue';
import GenresPage from './pages/GenresPage.vue';
import ManualPage from './pages/ManualPage.vue';
import NotFoundPage from './pages/NotFoundPage.vue';
import PrivacyPage from './pages/PrivacyPage.vue';
import PublishersPage from './pages/PublishersPage.vue';
import ShelfOrderPage from './pages/ShelfOrderPage.vue';
import SeriesEditPage from './pages/SeriesEditPage.vue';
import SeriesListPage from './pages/SeriesListPage.vue';
import TidyPage from './pages/TidyPage.vue';
import WishlistPage from './pages/WishlistPage.vue';

export const routes = [
  { path: '/', name: 'home', component: HomePage },
  { path: '/add', name: 'add', component: AddBookPage },
  { path: '/assistant', name: 'assistant', component: AssistantPage },
  { path: '/authors', name: 'authors', component: AuthorsListPage },
  { path: '/authors/:id(\\d+)', name: 'author-detail', component: AuthorDetailPage, props: true },
  { path: '/books/bulk-add', name: 'bulk-add', component: BulkAddPage },
  { path: '/books/:id(\\d+)', name: 'book-detail', component: BookDetailPage, props: true },
  { path: '/duplicates', name: 'duplicates', component: DuplicatesPage },
  {
    path: '/duplicates/merge/:kind(author|work|edition)/:idA(\\d+)/:idB(\\d+)',
    name: 'duplicate-merge',
    component: DuplicateMergePage,
    props: (route: RouteLocationNormalized) => ({
      kind: route.params.kind,
      idA: Number(route.params.idA),
      idB: Number(route.params.idB),
    }),
  },
  { path: '/help', name: 'help', component: HelpPage },
  { path: '/library', name: 'library', component: LibraryPage },
  { path: '/manual', name: 'manual', component: ManualPage, props: { document: 'user-guide', title: 'User manual' } },
  { path: '/privacy', name: 'privacy', component: PrivacyPage },
  { path: '/style', name: 'style', component: ManualPage, props: { document: 'style-guide', title: 'Style guide' } },
  { path: '/bookshop', name: 'bookshop', component: BookshopPage },
  { path: '/loans', name: 'loans', component: LoansPage },
  { path: '/genres', name: 'genres', component: GenresPage },
  { path: '/publishers', name: 'publishers', component: PublishersPage },
  { path: '/shelf-order', name: 'shelf-order', component: ShelfOrderPage },
  { path: '/series', name: 'series', component: SeriesListPage },
  { path: '/series/new', name: 'series-new', component: SeriesEditPage },
  { path: '/series/:id(\\d+)', name: 'series-edit', component: SeriesEditPage, props: true },
  { path: '/tidy', name: 'tidy', component: TidyPage },
  { path: '/wishlist', name: 'wishlist', component: WishlistPage },
  { path: '/:pathMatch(.*)*', name: 'not-found', component: NotFoundPage },
];

export function createBookcaseRouter(history: RouterHistory = createWebHistory(import.meta.env.BASE_URL)) {
  return createRouter({
    history,
    routes,
    // A link with a hash (a manual contents entry, a Help "More" link) scrolls to
    // that element once it exists; anything else keeps the default behaviour. A
    // page that loads its content late (the manual) scrolls itself on arrival.
    scrollBehavior(to) {
      if (!to.hash) return undefined;
      const id = decodeURIComponent(to.hash.slice(1));
      return window.document.getElementById(id) ? { el: to.hash, top: 0 } : false;
    },
  });
}
