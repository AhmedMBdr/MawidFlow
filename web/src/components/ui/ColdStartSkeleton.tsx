import { useTranslation } from 'react-i18next';

export interface ColdStartSkeletonProps {
  visible: boolean;
}

export function ColdStartSkeleton({ visible }: ColdStartSkeletonProps) {
  const { t } = useTranslation();

  if (!visible) {
    return null;
  }

  return (
    <div
      role="status"
      aria-live="polite"
      className="rounded-lg border border-hairline bg-surface-soft p-5 space-y-4"
    >
      <div className="flex items-start gap-3 text-start">
        <span
          aria-hidden="true"
          className="mt-1.5 h-2.5 w-2.5 shrink-0 rounded-full bg-warning animate-pulse motion-reduce:animate-none"
        />
        <div className="min-w-0 flex-1 space-y-1">
          <p className="type-body-sm font-semibold text-ink">{t('coldStart.title')}</p>
          <p className="type-caption text-muted">{t('coldStart.subtitle')}</p>
        </div>
      </div>
      <div className="space-y-2.5" aria-hidden="true">
        <div className="h-4 w-3/4 bg-surface-card rounded-md animate-pulse motion-reduce:animate-none" />
        <div className="h-4 w-1/2 bg-surface-card rounded-md animate-pulse motion-reduce:animate-none" />
        <div className="grid grid-cols-2 sm:grid-cols-3 gap-2 pt-1">
          <div className="h-11 bg-surface-card rounded-md animate-pulse motion-reduce:animate-none" />
          <div className="h-11 bg-surface-card rounded-md animate-pulse motion-reduce:animate-none" />
          <div className="h-11 bg-surface-card rounded-md animate-pulse motion-reduce:animate-none" />
        </div>
      </div>
    </div>
  );
}
