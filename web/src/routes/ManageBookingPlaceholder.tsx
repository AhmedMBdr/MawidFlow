import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router-dom';
import { useAppSettings } from '../context/AppSettingsContext';

// TODO(Phase 8): Replace this route shell with the self-service Manage Booking screen.
export function ManageBookingPlaceholder() {
  const { t } = useTranslation();
  const { refCode } = useParams<{ refCode?: string }>();
  const { terminology } = useAppSettings();

  return (
    <section className="mx-auto max-w-3xl rounded-xl border border-hairline bg-canvas p-6 sm:p-8 text-start space-y-4">
      <div className="inline-flex items-center rounded-full border border-hairline bg-surface-soft px-3 py-1 type-caption text-body">
        {t('placeholders.comingSoonBadge')}
      </div>
      <h1 className="type-display-sm text-ink">{t('placeholders.manageBooking.title')}</h1>
      <p className="type-body-md text-body">{t('placeholders.manageBooking.description')}</p>
      {refCode && (
        <p
          dir="ltr"
          translate="no"
          className="type-code font-mono tabular-nums max-w-full break-all text-ink bg-surface-card inline-block rounded-md px-3 py-1.5"
        >
          {refCode}
        </p>
      )}
      <p className="type-body-sm text-muted">{terminology.customer}</p>
      <div className="pt-2">
        <Link
          to="/"
          className="inline-flex min-h-[44px] min-w-[44px] items-center justify-center rounded-md border border-hairline bg-canvas px-4 py-2 type-button text-ink transition-colors hover:bg-surface-soft focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2"
        >
          {t('common.backToBooking')}
        </Link>
      </div>
    </section>
  );
}
