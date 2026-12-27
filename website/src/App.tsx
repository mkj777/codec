import { Suspense } from 'react';
import { Product } from './product/ui/Product';
import { Download } from './distribution/ui/Download';
import { Footer } from './shared/ui/Footer';
import { Header } from './shared/ui/Header';
import { Sunset } from './sunset/ui/Sunset';

export const App = () => (
  <>
    <a href="#main" className="fixed top-3 left-3 z-20 -translate-y-24 rounded-full bg-paper px-5 py-3 text-night focus:translate-y-0">Skip to content</a>
    <Header />
    <main id="main">
      <Sunset />
      <Suspense><Product /></Suspense>
      <Suspense><Download /></Suspense>
    </main>
    <Footer />
  </>
);
