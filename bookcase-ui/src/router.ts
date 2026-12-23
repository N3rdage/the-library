import {
  createRouter,
  createWebHistory,
  type LocationQuery,
  type RouteLocationNormalized,
  type RouteRecordRaw,
  type RouterHistory,
} from 'vue-router';
import AddBookPage from './pages/AddBookPage.vue';
import AddSetPage from './pages/AddSetPage.vue';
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
import SeriesPage from './pages/SeriesPage.vue';
import TidyPage from './pages/TidyPage.vue';
import CollectionReconPage from './pages/CollectionReconPage.vue';
import WishlistPage from './pages/WishlistPage.vue';

// The Library filters the Blazor book list also read from its query; the rest of an old query is dropped.
const libraryQueryKeys = ['q', 'group', 'category', 'genre', 'tag', 'series', 'status', 'author', 'page', 'removed'];

function pick(query: LocationQuery, keys: string[]): LocationQuery {
  return Object.fromEntries(Object.entries(query).filter(([key]) => keys.includes(key)));
}

export const routes: RouteRecordRaw[] = [
  { path: '/', name: 'home', component: HomePage },
  // The Blazor app's addresses where this app's differ, for old bookmarks and links.
  { path: '/books', redirect: (to) => ({ path: '/library', query: pick(to.query, libraryQueryKeys) }) },
  { path: '/books/add', redirect: { path: '/add', query: {} } },
  { path: '/shopping', redirect: { path: '/wishlist', query: {} } },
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
  { path: '/manual', name: 'manual', component: ManualPage, props: { document: 'user-guide' } },
  { path: '/privacy', name: 'privacy', component: PrivacyPage },
  { path: '/style', name: 'style', component: ManualPage, props: { document: 'style-guide' } },
  { path: '/bookshop', name: 'bookshop', component: BookshopPage },
  { path: '/loans', name: 'loans', component: LoansPage },
  { path: '/genres', name: 'genres', component: GenresPage },
  { path: '/publishers', name: 'publishers', component: PublishersPage },
  { path: '/shelf-order', name: 'shelf-order', component: ShelfOrderPage },
  { path: '/series', name: 'series', component: SeriesListPage },
  { path: '/series/new', name: 'series-new', component: SeriesEditPage },
  { path: '/series/add-set', name: 'series-add-set', component: AddSetPage },
  { path: '/series/:id(\\d+)', name: 'series-page', component: SeriesPage, props: true },
  { path: '/series/:id(\\d+)/edit', name: 'series-edit', component: SeriesEditPage, props: true },
  { path: '/tidy', name: 'tidy', component: TidyPage },
  { path: '/recon/collections', name: 'collection-recon', component: CollectionReconPage },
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
