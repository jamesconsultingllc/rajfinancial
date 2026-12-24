import { Toaster } from "@/components/ui/toaster";
import { Toaster as Sonner } from "@/components/ui/sonner";
import { TooltipProvider } from "@/components/ui/tooltip";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { BrowserRouter, Routes, Route, Navigate } from "react-router-dom";
import { HelmetProvider } from "react-helmet-async";
import { type ComponentType, type PropsWithChildren, lazy, Suspense, useEffect, useId, useLayoutEffect, useRef, useState } from "react";
import { I18nextProvider, useTranslation } from "react-i18next";
import i18n from "@/lib/i18n";
import { ThemeProvider } from "@/hooks/use-theme";
import { AuthProvider } from "@/auth/AuthProvider";
import { ProtectedRoute } from "@/auth/ProtectedRoute";
import { ApiErrorBoundary } from "@/components/errors/ApiErrorBoundary";
import { ApiError } from "@/types/api";

const skipFocusTimeoutMs = 15_000;

// A signed-in landing page can render a redirect spinner before its destination.
function continueSkip(parent: HTMLElement) {
  const observer = new MutationObserver(() => {
    if (document.activeElement !== document.body) return stop();
    const target = parent.querySelector("main") ?? parent.querySelector<HTMLElement>("h1, [role=alert] h2");
    if (!target) return;
    stop();
    if (!target.hasAttribute("tabindex")) target.tabIndex = -1;
    target.focus();
  });
  const timeout = window.setTimeout(stop, skipFocusTimeoutMs);
  function stop() {
    observer.disconnect();
    window.clearTimeout(timeout);
    document.removeEventListener("focusin", stop);
  }
  document.addEventListener("focusin", stop);
  observer.observe(parent, { childList: true, subtree: true });
}

function RouteFallback({ children, loading }: PropsWithChildren<{ loading?: boolean }>) {
  const { t } = useTranslation("routes");
  const skip = useRef<HTMLAnchorElement>(null);
  const main = useRef<HTMLElement>(null);
  const mainId = useId();

  useLayoutEffect(() => {
    const link = skip.current;
    const pending = main.current;
    return () => {
      // Replacing a focused skip link or main must not drop keyboard focus to the document.
      const focused = document.activeElement;
      if (loading && pending?.parentElement && (focused === pending || focused === link)) {
        continueSkip(pending.parentElement);
      }
    };
  }, [loading]);

  return (
    <>
      <a
        ref={skip}
        href={`#${mainId}`}
        className="sr-only bg-background text-foreground underline focus:not-sr-only focus:fixed focus:start-2 focus:top-2 focus:p-3"
        onClick={event => {
          event.preventDefault();
          main.current?.focus();
        }}
      >
        {t("skip")}
      </a>
      <main
        id={mainId}
        ref={main}
        tabIndex={-1}
        className="flex min-h-screen flex-col items-center justify-center gap-4 bg-background p-6 text-center text-foreground [overflow-wrap:anywhere]"
      >
        {children}
      </main>
    </>
  );
}

function RouteLoading() {
  const { t } = useTranslation("routes");
  const [mounted, setMounted] = useState(false);
  // Update an existing live region rather than inserting one already populated.
  useEffect(() => setMounted(true), []);
  return (
    <RouteFallback loading>
      <p role="status" aria-live="polite">{mounted && t("loading")}</p>
    </RouteFallback>
  );
}

function RouteLoadFailed() {
  const { t } = useTranslation("routes");
  const message = t("loadFailed");
  useEffect(() => {
    // Restore the title even when the next view has no Helmet title of its own.
    const previous = document.title;
    document.title = message;
    return () => {
      if (document.title === message) document.title = previous;
    };
  }, [message]);

  return (
    <RouteFallback>
      <div role="alert">
        <h1 className="text-xl font-bold">{message}</h1>
      </div>
      {/* A fresh document bypasses React.lazy's cached result without replaying a form. */}
      <a
        href="/"
        referrerPolicy="no-referrer"
        className="min-h-[44px] min-w-[44px] max-w-full rounded-lg p-3 underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
      >
        {t("home")}
      </a>
    </RouteFallback>
  );
}

function lazyPage(load: () => Promise<{ default: ComponentType }>) {
  // Only handle rejected imports. Render and API errors still reach ApiErrorBoundary.
  const Page = lazy(() => load().catch(() => {
    console.warn("Route module failed to load");
    return { default: RouteLoadFailed };
  }));
  return function LazyPage() {
    return (
      <Suspense fallback={<RouteLoading />}>
        <Page />
      </Suspense>
    );
  };
}

const Index = lazyPage(() => import("./pages/Index"));
const Dashboard = lazyPage(() => import("./pages/Dashboard"));
const AdminDashboard = lazyPage(() => import("./pages/AdminDashboard"));
const Settings = lazyPage(() => import("./pages/Settings"));
const Assets = lazyPage(() => import("./pages/Assets"));
const Contacts = lazyPage(() => import("./pages/Contacts"));
const NotFound = lazyPage(() => import("./pages/NotFound"));
const RealEstate = lazyPage(() => import("./pages/real-estate"));

/**
 * Predicate that determines which errors should bubble up to the nearest
 * error boundary (ApiErrorBoundary) rather than being handled in-component.
 *
 * @description Routes 401 (needs silent/interactive refresh), 403 (access
 * denied UI), and status 0 (network/API unreachable) into the global
 * boundary. Validation and other 4xx/5xx errors still surface via the
 * query's `error` property so individual screens can show inline UI.
 */
function shouldThrowApiError(error: unknown): boolean {
  return (
    error instanceof ApiError &&
    (error.status === 401 || error.status === 403 || error.status === 0)
  );
}

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 5 * 60 * 1000, // 5 minutes
      gcTime: 10 * 60 * 1000, // 10 minutes
      refetchOnWindowFocus: false,
      refetchOnMount: false,
      retry: 1,
      throwOnError: shouldThrowApiError,
    },
    mutations: {
      throwOnError: shouldThrowApiError,
    },
  },
});

/**
 * Root application component.
 *
 * @description Wraps the app with provider hierarchy:
 * 1. HelmetProvider — SEO/head management
 * 2. I18nextProvider — Internationalization context
 * 3. AuthProvider — MSAL authentication context
 * 4. ThemeProvider — Custom dark/light theme context
 * 5. QueryClientProvider — TanStack React Query for data fetching
 * 6. TooltipProvider — Radix tooltip context
 * 7. BrowserRouter — Client-side routing
 *
 * Public routes (landing page) are accessible without auth.
 * Dashboard routes require authentication via ProtectedRoute.
 */
const App = () => (
  <HelmetProvider>
    <I18nextProvider i18n={i18n}>
    <AuthProvider>
      <ThemeProvider>
        <QueryClientProvider client={queryClient}>
          <TooltipProvider>
            <Toaster />
            <Sonner />
            <BrowserRouter>
              <ApiErrorBoundary>
                <Routes>
                {/* Public routes */}
                <Route path="/" element={<Index />} />

                {/* Protected client routes */}
                <Route
                  path="/dashboard"
                  element={
                    <ProtectedRoute policy="RequireClient">
                      <Dashboard />
                    </ProtectedRoute>
                  }
                />
                <Route
                  path="/portfolio"
                  element={
                    <ProtectedRoute policy="RequireClient">
                      <Dashboard />
                    </ProtectedRoute>
                  }
                />
                <Route
                  path="/assets"
                  element={
                    <ProtectedRoute policy="RequireClient">
                      <Assets />
                    </ProtectedRoute>
                  }
                />
                <Route
                  path="/contacts"
                  element={
                    <ProtectedRoute policy="RequireClient">
                      <Contacts />
                    </ProtectedRoute>
                  }
                />
                {/* Real Estate routes */}
                <Route
                  path="/real-estate"
                  element={
                    <ProtectedRoute policy="RequireClient">
                      <RealEstate />
                    </ProtectedRoute>
                  }
                />

                {/* Settings routes */}
                <Route
                  path="/settings/:tab"
                  element={
                    <ProtectedRoute policy="RequireAuthenticated">
                      <Settings />
                    </ProtectedRoute>
                  }
                />
                <Route path="/settings" element={<Navigate to="/settings/profile" replace />} />
                <Route path="/profile" element={<Navigate to="/settings/profile" replace />} />

                {/* Admin routes */}
                <Route
                  path="/admin/dashboard"
                  element={
                    <ProtectedRoute policy="RequireAdministrator">
                      <AdminDashboard />
                    </ProtectedRoute>
                  }
                />
                <Route
                  path="/admin/users"
                  element={
                    <ProtectedRoute policy="RequireAdministrator">
                      <AdminDashboard />
                    </ProtectedRoute>
                  }
                />
                <Route
                  path="/admin/*"
                  element={
                    <ProtectedRoute policy="RequireAdministrator">
                      <AdminDashboard />
                    </ProtectedRoute>
                  }
                />

                {/* Catch-all */}
                <Route path="*" element={<NotFound />} />
                </Routes>
              </ApiErrorBoundary>
            </BrowserRouter>
          </TooltipProvider>
        </QueryClientProvider>
      </ThemeProvider>
    </AuthProvider>
    </I18nextProvider>
  </HelmetProvider>
);

export default App;
