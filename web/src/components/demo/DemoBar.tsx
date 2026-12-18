import { lazy, Suspense, useState, useSyncExternalStore } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { authStore } from '../../api/authStore';
import { isApiError } from '../../api/problemDetails';
import type { components } from '../../api/schema';
import type { SupportedLocale } from '../../i18n';
import { formatBusinessDateTime } from '../../utils/format';
import { Button } from '../ui/Button';
import { ModalDialog } from '../ui/ModalDialog';
import { useToast } from '../ui/Toast';
import {
  fetchDemoStatus,
  loginDemoPersona,
  logoutDemoSession,
  resetDemoData,
  type DemoPersona,
  type DemoProfile,
} from './demoApi';

const DISMISS_STORAGE_KEY = 'mwf.demoBar.dismissed';

const ConcurrentSimulatorModal = lazy(() =>
  import('./ConcurrentSimulatorModal').then((module) => ({
    default: module.ConcurrentSimulatorModal,
  })),
);

type PublicSettingsResponse = components['schemas']['PublicSettingsResponse'];

export interface DemoBarProps {
  settings?: PublicSettingsResponse;
  onDemoReset?: () => void;
}

function readDismissedState(): boolean {
  try {
    return typeof sessionStorage !== 'undefined' && sessionStorage.getItem(DISMISS_STORAGE_KEY) === '1';
  } catch {
    return false;
  }
}

function writeDismissedState(dismissed: boolean): void {
  try {
    if (typeof sessionStorage === 'undefined') {
      return;
    }
    if (dismissed) {
      sessionStorage.setItem(DISMISS_STORAGE_KEY, '1');
    } else {
      sessionStorage.removeItem(DISMISS_STORAGE_KEY);
    }
  } catch {
    // Ignore storage restriction errors.
  }
}

export function DemoBar({ settings, onDemoReset }: DemoBarProps) {
  const { t, i18n } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { notify } = useToast();

  const locale: SupportedLocale = i18n.language === 'ar' ? 'ar' : 'en';
  const authUser = useSyncExternalStore(authStore.subscribeAuth, authStore.getAuthUser);

  const [dismissed, setDismissed] = useState<boolean>(() => readDismissedState());
  const [busyPersona, setBusyPersona] = useState<DemoPersona | 'Public' | null>(null);
  const [resetOpen, setResetOpen] = useState(false);
  const [selectedProfile, setSelectedProfile] = useState<DemoProfile>('Cairo');
  const [resetting, setResetting] = useState(false);
  const [resetError, setResetError] = useState<string | null>(null);
  const [simulatorOpen, setSimulatorOpen] = useState(false);

  const { data: demoStatus } = useQuery({
    queryKey: ['demo', 'status'],
    queryFn: fetchDemoStatus,
    staleTime: 30_000,
    retry: false,
  });

  if (!demoStatus || !demoStatus.enabled) {
    return null;
  }

  const timeZoneId =
    settings?.timeZoneId || (demoStatus.profile === 'Riyadh' ? 'Asia/Riyadh' : 'Africa/Cairo');

  const lastResetLabel = demoStatus.lastResetAtUtc
    ? t('demo.lastReset', {
        time: formatBusinessDateTime(demoStatus.lastResetAtUtc, timeZoneId, locale),
      })
    : t('demo.neverReset');

  const handleDismiss = (nextDismissed: boolean) => {
    setDismissed(nextDismissed);
    writeDismissedState(nextDismissed);
  };

  const handlePublicBooking = async () => {
    setBusyPersona('Public');
    try {
      await logoutDemoSession();
      navigate('/');
    } catch {
      notify({ tone: 'error', title: t('errors.generic') });
    } finally {
      setBusyPersona(null);
    }
  };

  const handlePersonaLogin = async (persona: DemoPersona) => {
    setBusyPersona(persona);
    try {
      await loginDemoPersona(persona);
      navigate('/admin');
    } catch {
      notify({ tone: 'error', title: t('errors.generic') });
    } finally {
      setBusyPersona(null);
    }
  };

  const openResetModal = () => {
    setSelectedProfile(demoStatus.profile);
    setResetError(null);
    setResetOpen(true);
  };

  const handleConfirmReset = async () => {
    setResetting(true);
    setResetError(null);
    try {
      await resetDemoData(selectedProfile);
      await queryClient.invalidateQueries();
      setResetOpen(false);
      notify({ tone: 'success', title: t('demo.resetSuccess') });
      onDemoReset?.();
    } catch (err) {
      if (isApiError(err) && err.status === 429) {
        const seconds = err.retryAfterSeconds ?? 60;
        const message = t('demo.resetCooldown', { seconds });
        setResetError(message);
        notify({ tone: 'warning', title: message });
      } else {
        const message = t('errors.generic');
        setResetError(message);
        notify({ tone: 'error', title: message });
      }
    } finally {
      setResetting(false);
    }
  };

  if (dismissed) {
    return (
      <div className="fixed bottom-4 start-4 z-40">
        <button
          type="button"
          onClick={() => handleDismiss(false)}
          className="min-h-[44px] min-w-[44px] rounded-full bg-surface-dark px-4 py-2 text-xs font-medium text-on-dark shadow-elevated border border-[rgba(255,255,255,0.16)] hover:bg-surface-dark-elevated focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-on-dark focus-visible:ring-offset-2 focus-visible:ring-offset-surface-dark"
        >
          {t('demo.showBar')}
        </button>
      </div>
    );
  }

  const personaButtons: Array<{ persona: DemoPersona; label: string; isActive: boolean }> = [
    {
      persona: 'Admin',
      label: t('demo.admin'),
      isActive: authUser?.role === 'Admin',
    },
    {
      persona: 'Receptionist',
      label: t('demo.receptionist'),
      isActive: authUser?.role === 'Receptionist',
    },
    {
      persona: 'DrSara',
      label: t('demo.drSara'),
      isActive: authUser?.role === 'Provider',
    },
  ];

  const controlClass =
    'inline-flex items-center justify-center rounded-md min-h-[44px] min-w-[44px] px-3 py-1.5 text-xs font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-on-dark focus-visible:ring-offset-2 focus-visible:ring-offset-surface-dark disabled:opacity-50';

  return (
    <>
      <aside
        aria-label={t('demo.badge')}
        className="demo-bar w-full bg-surface-dark text-on-dark border-b border-[rgba(255,255,255,0.12)] px-4 py-2"
      >
        <div className="mx-auto flex max-w-7xl flex-wrap items-center justify-between gap-2">
          <div className="flex flex-wrap items-center gap-2 min-w-0">
            <span className="inline-flex items-center gap-2 rounded-full bg-surface-dark-elevated px-3 py-1 text-xs font-semibold text-on-dark border border-[rgba(255,255,255,0.16)]">
              <span className="h-2 w-2 rounded-full bg-primary" aria-hidden="true" />
              <span>{t('demo.badge')}</span>
            </span>
            <span className="text-xs text-on-dark-soft tabular-nums">{lastResetLabel}</span>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <button
              type="button"
              onClick={() => void handlePublicBooking()}
              disabled={busyPersona !== null}
              aria-pressed={authUser === null}
              className={`${controlClass} ${
                authUser === null
                  ? 'bg-primary text-on-primary'
                  : 'bg-surface-dark-elevated text-on-dark hover:bg-[rgba(255,255,255,0.14)]'
              }`}
            >
              {t('demo.publicBooking')}
            </button>

            {personaButtons.map(({ persona, label, isActive }) => (
              <button
                key={persona}
                type="button"
                onClick={() => void handlePersonaLogin(persona)}
                disabled={busyPersona !== null}
                aria-pressed={isActive}
                className={`${controlClass} ${
                  isActive
                    ? 'bg-primary text-on-primary'
                    : 'bg-surface-dark-elevated text-on-dark hover:bg-[rgba(255,255,255,0.14)]'
                }`}
              >
                {label}
              </button>
            ))}

            <button
              type="button"
              onClick={openResetModal}
              disabled={busyPersona !== null}
              className={`${controlClass} border border-[rgba(255,255,255,0.2)] bg-transparent text-on-dark hover:bg-surface-dark-elevated`}
            >
              {t('demo.resetData')}
            </button>

            <button
              type="button"
              onClick={() => setSimulatorOpen(true)}
              disabled={busyPersona !== null}
              className={`${controlClass} border border-[rgba(255,255,255,0.2)] bg-surface-dark-elevated text-on-dark hover:bg-[rgba(255,255,255,0.14)]`}
            >
              {t('demo.simulateConcurrency')}
            </button>

            <button
              type="button"
              onClick={() => handleDismiss(true)}
              aria-label={t('demo.dismiss')}
              className={`${controlClass} text-on-dark-soft hover:text-on-dark hover:bg-surface-dark-elevated`}
            >
              <svg
                aria-hidden="true"
                className="h-4 w-4"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                strokeWidth="2"
                strokeLinecap="round"
                strokeLinejoin="round"
              >
                <path d="M18 6 6 18" />
                <path d="m6 6 12 12" />
              </svg>
            </button>
          </div>
        </div>
      </aside>

      <ModalDialog
        open={resetOpen}
        onClose={() => {
          if (!resetting) {
            setResetOpen(false);
          }
        }}
        title={t('demo.resetTitle')}
        description={t('demo.resetWarning')}
      >
        <div className="space-y-4">
          <div>
            <label
              htmlFor="demo-reset-profile"
              className="block type-body-sm font-medium text-ink mb-1"
            >
              {t('demo.resetProfileLabel')}
            </label>
            <select
              id="demo-reset-profile"
              name="demoProfile"
              autoComplete="off"
              value={selectedProfile}
              onChange={(event) => setSelectedProfile(event.target.value as DemoProfile)}
              disabled={resetting}
              className="w-full min-h-[44px] rounded-md border border-hairline bg-canvas px-3 py-2 text-sm text-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
            >
              <option value="Cairo">{t('demo.profileCairo')}</option>
              <option value="Riyadh">{t('demo.profileRiyadh')}</option>
            </select>
          </div>

          {resetError && (
            <p
              role="alert"
              className="rounded-md border border-error bg-surface-soft px-3 py-2 text-sm text-[#991b1b]"
            >
              {resetError}
            </p>
          )}

          <div className="flex flex-wrap items-center justify-end gap-2">
            <Button
              variant="secondary"
              onClick={() => setResetOpen(false)}
              disabled={resetting}
            >
              {t('common.cancel')}
            </Button>
            <Button
              variant="primary"
              loading={resetting}
              onClick={() => void handleConfirmReset()}
            >
              {t('demo.resetConfirm')}
            </Button>
          </div>
        </div>
      </ModalDialog>

      {simulatorOpen && (
        <Suspense fallback={null}>
          <ConcurrentSimulatorModal
            open={simulatorOpen}
            onClose={() => setSimulatorOpen(false)}
            profile={demoStatus.profile}
            timeZoneId={timeZoneId}
          />
        </Suspense>
      )}
    </>
  );
}
