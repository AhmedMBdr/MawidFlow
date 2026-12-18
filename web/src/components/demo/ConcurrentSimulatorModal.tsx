import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError, isApiError } from '../../api/problemDetails';
import type { SupportedLocale } from '../../i18n';
import { formatBusinessDateTime } from '../../utils/format';
import { Button } from '../ui/Button';
import { ModalDialog } from '../ui/ModalDialog';
import {
  findNextOpenSimulatorTarget,
  getDemoCustomerPair,
  submitPublicBooking,
  type CreatePublicBookingResponse,
  type DemoProfile,
  type SimulatorTarget,
} from './demoApi';

export interface ConcurrentSimulatorModalProps {
  open: boolean;
  onClose: () => void;
  profile: DemoProfile;
  timeZoneId: string;
}

interface SimulationOutcome {
  labelKey: 'simulator.customerA' | 'simulator.customerB';
  kind: 'winner' | 'conflict' | 'error';
  status: number;
  booking?: CreatePublicBookingResponse;
  error?: ApiError;
  message?: string;
}

export function ConcurrentSimulatorModal({
  open,
  onClose,
  profile,
  timeZoneId,
}: ConcurrentSimulatorModalProps) {
  const { t, i18n } = useTranslation();
  const locale: SupportedLocale = i18n.language === 'ar' ? 'ar' : 'en';

  const [target, setTarget] = useState<SimulatorTarget | null>(null);
  const [resolving, setResolving] = useState(false);
  const [loadError, setLoadError] = useState(false);
  const [running, setRunning] = useState(false);
  const [outcomes, setOutcomes] = useState<SimulationOutcome[] | null>(null);

  const loadTarget = useCallback(async () => {
    setResolving(true);
    setLoadError(false);
    setOutcomes(null);
    try {
      const nextTarget = await findNextOpenSimulatorTarget(timeZoneId);
      setTarget(nextTarget);
    } catch {
      setTarget(null);
      setLoadError(true);
    } finally {
      setResolving(false);
    }
  }, [timeZoneId]);

  useEffect(() => {
    if (open) {
      void loadTarget();
    } else {
      setOutcomes(null);
    }
  }, [open, loadTarget]);

  const handleRunSimulation = async () => {
    if (!target) {
      return;
    }

    setRunning(true);
    const [customerA, customerB] = getDemoCustomerPair(profile);

    const requestFor = (customer: typeof customerA) => ({
      serviceId: target.service.id,
      providerId: target.provider.id,
      startUtc: target.slot.startUtc,
      fullName: customer.fullName,
      phoneCountryCode: customer.phoneCountryCode,
      phoneNational: customer.phoneNational,
      email: customer.email,
      preferredLocale: customer.preferredLocale,
    });

    const settled = await Promise.allSettled([
      submitPublicBooking(requestFor(customerA), crypto.randomUUID()),
      submitPublicBooking(requestFor(customerB), crypto.randomUUID()),
    ]);

    const mapped: SimulationOutcome[] = settled.map((result, index) => {
      const labelKey = index === 0 ? 'simulator.customerA' : 'simulator.customerB';
      if (result.status === 'fulfilled') {
        return {
          labelKey,
          kind: 'winner',
          status: 201,
          booking: result.value,
        };
      }

      if (isApiError(result.reason)) {
        return {
          labelKey,
          kind: result.reason.status === 409 ? 'conflict' : 'error',
          status: result.reason.status,
          error: result.reason,
        };
      }

      return {
        labelKey,
        kind: 'error',
        status: 500,
        message: result.reason instanceof Error ? result.reason.message : t('errors.generic'),
      };
    });

    setOutcomes(mapped);
    setRunning(false);
  };

  const providerName = target
    ? locale === 'ar'
      ? target.provider.nameAr
      : target.provider.nameEn
    : '';

  const serviceName = target
    ? locale === 'ar'
      ? target.service.nameAr
      : target.service.nameEn
    : '';

  const slotLabel = target
    ? formatBusinessDateTime(target.slot.startUtc, timeZoneId, locale)
    : '';

  return (
    <ModalDialog
      open={open}
      onClose={onClose}
      title={t('simulator.title')}
      description={t('simulator.subtitle')}
      size="xl"
    >
      <div className="space-y-4">
        {resolving && (
          <p className="type-body-sm text-muted">{t('common.loading')}</p>
        )}

        {!resolving && loadError && (
          <div className="flex flex-wrap items-center justify-between gap-3 rounded-md border border-error bg-surface-soft p-4 text-sm text-[#991b1b]">
            <span>{t('simulator.loadFailed')}</span>
            <Button variant="secondary" onClick={() => void loadTarget()}>
              {t('common.retry')}
            </Button>
          </div>
        )}

        {!resolving && !loadError && !target && (
          <div className="rounded-md border border-hairline bg-surface-soft p-4 text-sm text-body">
            {t('simulator.noOpenSlot')}
          </div>
        )}

        {!resolving && target && (
          <div className="grid grid-cols-1 sm:grid-cols-3 gap-3 rounded-md border border-hairline bg-surface-soft p-3 text-start">
            <div className="min-w-0">
              <p className="type-caption text-muted">{t('simulator.providerLabel')}</p>
              <p className="type-body-sm font-semibold text-ink truncate">{providerName}</p>
            </div>
            <div className="min-w-0">
              <p className="type-caption text-muted">{t('simulator.serviceLabel')}</p>
              <p className="type-body-sm font-semibold text-ink truncate">{serviceName}</p>
            </div>
            <div className="min-w-0">
              <p className="type-caption text-muted">{t('simulator.slotLabel')}</p>
              <p className="type-body-sm font-semibold text-ink tabular-nums">{slotLabel}</p>
            </div>
          </div>
        )}

        <div className="flex flex-wrap items-center gap-2">
          <Button
            variant="primary"
            disabled={!target || resolving}
            loading={running}
            onClick={() => void handleRunSimulation()}
          >
            {running ? t('simulator.runningButton') : t('simulator.runButton')}
          </Button>

          {outcomes && (
            <Button
              variant="secondary"
              disabled={running || resolving}
              onClick={() => void loadTarget()}
            >
              {t('simulator.rerunButton')}
            </Button>
          )}
        </div>

        {outcomes && (
          <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
            {outcomes.map((outcome) => {
              if (outcome.kind === 'winner' && outcome.booking) {
                return (
                  <section
                    key={outcome.labelKey}
                    className="min-w-0 rounded-lg border border-hairline border-s-4 border-s-success bg-surface-soft p-4 space-y-2 text-start"
                  >
                    <p className="type-caption text-muted">{t(outcome.labelKey)}</p>
                    <h3 className="type-title-sm text-ink">{t('simulator.winnerHeading')}</h3>
                    <div className="flex items-center justify-between gap-2 text-sm">
                      <span className="text-body">{t('simulator.statusCodeLabel')}</span>
                      <span className="font-mono tabular-nums text-ink">{outcome.status}</span>
                    </div>
                    <div className="flex items-center justify-between gap-2 text-sm">
                      <span className="text-body">{t('simulator.referenceCodeLabel')}</span>
                      <span translate="no" className="font-mono font-semibold tabular-nums text-ink">
                        {outcome.booking.referenceCode}
                      </span>
                    </div>
                  </section>
                );
              }

              const problem = outcome.error?.problem;
              const alternatives = problem?.alternatives ?? [];

              return (
                <section
                  key={outcome.labelKey}
                  className="min-w-0 rounded-lg border border-hairline border-s-4 border-s-error bg-surface-soft p-4 space-y-3 text-start"
                >
                  <p className="type-caption text-muted">{t(outcome.labelKey)}</p>
                  <h3 className="type-title-sm text-ink">
                    {outcome.kind === 'conflict'
                      ? t('simulator.conflictHeading')
                      : t('errors.generic')}
                  </h3>
                  <div className="flex items-center justify-between gap-2 text-sm">
                    <span className="text-body">{t('simulator.statusCodeLabel')}</span>
                    <span className="font-mono tabular-nums text-ink">{outcome.status}</span>
                  </div>

                  {alternatives.length > 0 && (
                    <div className="space-y-1">
                      <p className="type-caption font-semibold text-ink">
                        {t('simulator.alternativesHeading')}
                      </p>
                      <ul className="space-y-1 text-xs text-body">
                        {alternatives.map((alt) => (
                          <li key={`${alt.providerId}-${alt.startUtc}`} className="tabular-nums">
                            {locale === 'ar' ? alt.providerNameAr : alt.providerNameEn} (
                            {formatBusinessDateTime(alt.startUtc, timeZoneId, locale)})
                          </li>
                        ))}
                      </ul>
                    </div>
                  )}

                  {problem && (
                    <div className="min-w-0 space-y-1">
                      <p className="type-caption font-semibold text-ink">
                        {t('simulator.problemJsonHeading')}
                      </p>
                      <pre
                        dir="ltr"
                        translate="no"
                        className="rounded-md border border-hairline bg-canvas p-3 font-mono text-xs text-ink overflow-x-auto max-w-full min-w-0 whitespace-pre-wrap break-words"
                      >
                        {JSON.stringify(problem, null, 2)}
                      </pre>
                    </div>
                  )}

                  {!problem && outcome.message && (
                    <p className="text-xs text-[#991b1b]">{outcome.message}</p>
                  )}
                </section>
              );
            })}
          </div>
        )}
      </div>
    </ModalDialog>
  );
}
