import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, NavLink } from 'react-router-dom';
import { useAppSettings } from '../../context/AppSettingsContext';
import { getBusinessInitials } from '../../styles/theme';

const NAV_LINK_BASE =
  'inline-flex min-h-[44px] min-w-[44px] items-center justify-center rounded-md px-3 py-2 type-nav-link transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2';

export function TopNav() {
  const { t } = useTranslation();
  const { settings, locale, toggleLocale } = useAppSettings();
  const [logoError, setLogoError] = useState(false);

  useEffect(() => {
    setLogoError(false);
  }, [settings.logoUrl]);

  const localizedName = (locale === 'ar' ? settings.nameAr : settings.nameEn).trim();
  const businessName = localizedName || t('common.appName');
  const showLogoImage = Boolean(settings.logoUrl) && !logoError;

  const navLinkClass = ({ isActive }: { isActive: boolean }) =>
    `${NAV_LINK_BASE} ${
      isActive
        ? 'bg-surface-card text-ink font-semibold'
        : 'text-body hover:bg-surface-soft hover:text-ink'
    }`;

  return (
    <header className="top-nav bg-canvas text-ink border-b border-hairline">
      <div className="mx-auto flex min-h-16 max-w-7xl flex-wrap items-center justify-between gap-3 px-4 py-2 sm:px-6">
        <Link
          to="/"
          className="inline-flex min-h-[44px] min-w-[44px] max-w-full items-center gap-3 rounded-md px-1 py-1 text-start focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2"
        >
          {showLogoImage ? (
            <img
              src={settings.logoUrl ?? ''}
              alt={businessName}
              width={36}
              height={36}
              onError={() => setLogoError(true)}
              className="h-9 w-9 shrink-0 rounded-full border border-hairline object-cover"
            />
          ) : (
            <span
              aria-hidden="true"
              className="inline-flex h-9 w-9 shrink-0 items-center justify-center rounded-full border border-hairline bg-surface-card type-body-sm font-semibold text-ink"
            >
              {getBusinessInitials(businessName)}
            </span>
          )}
          <span className="type-title-sm text-ink truncate">{businessName}</span>
        </Link>

        <nav aria-label={t('nav.mainNav')} className="flex flex-wrap items-center gap-2">
          <NavLink to="/" end className={navLinkClass}>
            {t('nav.publicBooking')}
          </NavLink>
          <NavLink to="/manage" className={navLinkClass}>
            {t('nav.manageBooking')}
          </NavLink>
          <button
            type="button"
            lang={locale === 'ar' ? 'en' : 'ar'}
            onClick={() => void toggleLocale()}
            className="inline-flex min-h-[44px] min-w-[44px] items-center justify-center rounded-md border border-hairline bg-canvas px-3 py-2 type-nav-link text-ink transition-colors hover:bg-surface-soft active:bg-surface-card focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2"
          >
            {t('common.switchLanguage')}
          </button>
        </nav>
      </div>
    </header>
  );
}
