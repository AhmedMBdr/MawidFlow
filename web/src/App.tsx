import { lazy, Suspense, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { BrowserRouter, Route, Routes } from 'react-router-dom';
import { subscribeColdStart } from './api/client';
import { DemoBar } from './components/demo/DemoBar';
import { TopNav } from './components/layout/TopNav';
import { ColdStartSkeleton } from './components/ui/ColdStartSkeleton';
import { ToastProvider } from './components/ui/Toast';
import { AppSettingsProvider, useAppSettings } from './context/AppSettingsContext';
import { ManageBookingPlaceholder } from './routes/ManageBookingPlaceholder';
import { PublicBookingPlaceholder } from './routes/PublicBookingPlaceholder';

const AdminRouteShell = lazy(() => import('./routes/admin/AdminRouteShell'));

function RouteSuspenseFallback() {
  const { t } = useTranslation();

  return (
    <div
      role="status"
      aria-live="polite"
      className="rounded-xl border border-hairline bg-surface-soft p-6 type-body-sm text-body"
    >
      {t('common.loading')}
    </div>
  );
}

function AppShellLayout() {
  const { t } = useTranslation();
  const { settings } = useAppSettings();
  const [isColdStarting, setIsColdStarting] = useState(false);

  useEffect(() => subscribeColdStart(setIsColdStarting), []);

  return (
    <div className="min-h-screen flex flex-col bg-canvas text-ink">
      <a
        href="#main-content"
        className="sr-only focus:not-sr-only focus:fixed focus:top-2 focus:start-2 focus:z-50 focus:inline-flex focus:min-h-[44px] focus:items-center focus:rounded-md focus:bg-primary focus:px-4 focus:py-2 focus:type-button focus:text-on-primary"
      >
        {t('common.skipToContent')}
      </a>

      <DemoBar settings={settings} />
      <TopNav />

      <main
        id="main-content"
        className="mx-auto w-full max-w-7xl flex-1 px-4 py-6 sm:px-6 space-y-6"
      >
        <ColdStartSkeleton visible={isColdStarting} />
        <Suspense fallback={<RouteSuspenseFallback />}>
          <Routes>
            <Route path="/" element={<PublicBookingPlaceholder />} />
            <Route path="/manage" element={<ManageBookingPlaceholder />} />
            <Route path="/manage/:refCode" element={<ManageBookingPlaceholder />} />
            <Route path="/admin/login" element={<AdminRouteShell section="login" />} />
            <Route path="/admin" element={<AdminRouteShell section="dashboard" />} />
            <Route path="/admin/calendar" element={<AdminRouteShell section="calendar" />} />
            <Route path="/admin/catalog" element={<AdminRouteShell section="catalog" />} />
            <Route path="/admin/customers" element={<AdminRouteShell section="customers" />} />
            <Route path="/admin/settings" element={<AdminRouteShell section="settings" />} />
          </Routes>
        </Suspense>
      </main>
    </div>
  );
}

export function AppRoutes() {
  return (
    <ToastProvider>
      <AppSettingsProvider>
        <AppShellLayout />
      </AppSettingsProvider>
    </ToastProvider>
  );
}

export default function App() {
  return (
    <BrowserRouter>
      <AppRoutes />
    </BrowserRouter>
  );
}
