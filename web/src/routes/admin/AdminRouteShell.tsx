import { useTranslation } from 'react-i18next';
import { NavLink, useLocation } from 'react-router-dom';
import { useAppSettings } from '../../context/AppSettingsContext';

export type AdminSection =
  | 'login'
  | 'dashboard'
  | 'calendar'
  | 'catalog'
  | 'customers'
  | 'settings';

export interface AdminRouteShellProps {
  section?: AdminSection;
}

const SECTION_COPY_KEYS: Record<
  AdminSection,
  { titleKey: string; descriptionKey: string }
> = {
  login: {
    titleKey: 'placeholders.login.title',
    descriptionKey: 'placeholders.login.description',
  },
  dashboard: {
    titleKey: 'placeholders.adminDashboard.title',
    descriptionKey: 'placeholders.adminDashboard.description',
  },
  calendar: {
    titleKey: 'placeholders.adminCalendar.title',
    descriptionKey: 'placeholders.adminCalendar.description',
  },
  catalog: {
    titleKey: 'placeholders.adminCatalog.title',
    descriptionKey: 'placeholders.adminCatalog.description',
  },
  customers: {
    titleKey: 'placeholders.adminCustomers.title',
    descriptionKey: 'placeholders.adminCustomers.description',
  },
  settings: {
    titleKey: 'placeholders.adminSettings.title',
    descriptionKey: 'placeholders.adminSettings.description',
  },
};

const ADMIN_NAV_ITEMS: Array<{ to: string; labelKey: string; end?: boolean }> = [
  { to: '/admin', labelKey: 'nav.adminDashboard', end: true },
  { to: '/admin/calendar', labelKey: 'nav.calendar' },
  { to: '/admin/catalog', labelKey: 'nav.catalog' },
  { to: '/admin/customers', labelKey: 'nav.customers' },
  { to: '/admin/settings', labelKey: 'nav.settings' },
];

function resolveSectionFromPath(pathname: string): AdminSection {
  if (pathname.startsWith('/admin/login')) {
    return 'login';
  }
  if (pathname.startsWith('/admin/calendar')) {
    return 'calendar';
  }
  if (pathname.startsWith('/admin/catalog')) {
    return 'catalog';
  }
  if (pathname.startsWith('/admin/customers')) {
    return 'customers';
  }
  if (pathname.startsWith('/admin/settings')) {
    return 'settings';
  }
  return 'dashboard';
}

// TODO(Phase 9): Replace each admin section shell with full operational views and auth guard.
export default function AdminRouteShell({ section }: AdminRouteShellProps) {
  const { t } = useTranslation();
  const { pathname } = useLocation();
  const { terminology } = useAppSettings();

  const activeSection = section ?? resolveSectionFromPath(pathname);
  const copyKeys = SECTION_COPY_KEYS[activeSection];

  return (
    <div
      className={
        activeSection === 'login'
          ? 'grid grid-cols-1 gap-6'
          : 'grid grid-cols-1 gap-6 lg:grid-cols-[240px_minmax(0,1fr)]'
      }
    >
      {activeSection !== 'login' && (
        <aside
          aria-label={t('nav.staffPortal')}
          className="admin-sidebar min-w-0 rounded-xl border border-hairline bg-canvas p-3"
        >
          <nav aria-label={t('nav.staffPortal')} className="flex flex-wrap gap-2 lg:flex-col">
            {ADMIN_NAV_ITEMS.map((item) => (
              <NavLink
                key={item.to}
                to={item.to}
                end={item.end}
                className={({ isActive }) =>
                  `inline-flex min-h-[44px] min-w-[44px] items-center rounded-md px-3 py-2 type-nav-link transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2 ${
                    isActive
                      ? 'bg-primary text-on-primary font-semibold'
                      : 'text-body hover:bg-surface-soft hover:text-ink'
                  }`
                }
              >
                {t(item.labelKey)}
              </NavLink>
            ))}
          </nav>
        </aside>
      )}

      <section className="min-w-0 rounded-xl border border-hairline bg-canvas p-6 sm:p-8 text-start space-y-4">
        <div className="inline-flex items-center rounded-full border border-hairline bg-surface-soft px-3 py-1 type-caption text-body">
          {t('placeholders.comingSoonBadge')}
        </div>
        <h1 className="type-display-sm text-ink">{t(copyKeys.titleKey)}</h1>
        <p className="type-body-md text-body">{t(copyKeys.descriptionKey)}</p>
        <p className="type-body-sm text-muted">
          {terminology.providers} / {terminology.customers}
        </p>
      </section>
    </div>
  );
}
