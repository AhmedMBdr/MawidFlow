import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useRef,
  useState,
  type ReactNode,
} from 'react';
import { useTranslation } from 'react-i18next';
import { Button } from './Button';

export type ToastTone = 'success' | 'warning' | 'error' | 'info';

export interface ToastInput {
  tone: ToastTone;
  title: string;
  description?: string;
}

interface ToastItem extends ToastInput {
  id: number;
}

interface ToastContextValue {
  notify: (toast: ToastInput) => void;
}

const ToastContext = createContext<ToastContextValue | null>(null);

const TONE_BORDER_CLASS: Record<ToastTone, string> = {
  success: 'border-s-success',
  warning: 'border-s-warning',
  error: 'border-s-error',
  info: 'border-s-brand-accent',
};

export function ToastProvider({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  const [toasts, setToasts] = useState<ToastItem[]>([]);
  const nextIdRef = useRef(1);
  const timersRef = useRef<Map<number, ReturnType<typeof setTimeout>>>(new Map());

  const dismiss = useCallback((id: number) => {
    const timer = timersRef.current.get(id);
    if (timer) {
      clearTimeout(timer);
      timersRef.current.delete(id);
    }
    setToasts((prev) => prev.filter((item) => item.id !== id));
  }, []);

  const notify = useCallback(
    (input: ToastInput) => {
      const id = nextIdRef.current++;
      setToasts((prev) => [...prev, { ...input, id }]);
      const timer = setTimeout(() => {
        dismiss(id);
      }, 5000);
      timersRef.current.set(id, timer);
    },
    [dismiss],
  );

  useEffect(() => {
    const timers = timersRef.current;
    return () => {
      timers.forEach((timer) => clearTimeout(timer));
      timers.clear();
    };
  }, []);

  return (
    <ToastContext.Provider value={{ notify }}>
      {children}
      <div
        className="toast-region fixed bottom-4 inset-x-4 sm:inset-x-auto sm:end-4 z-50 flex flex-col gap-2 sm:w-full sm:max-w-sm pointer-events-none"
        aria-live="polite"
      >
        {toasts.map((toast) => (
          <div
            key={toast.id}
            role={toast.tone === 'error' ? 'alert' : 'status'}
            className={`pointer-events-auto flex items-start justify-between gap-3 rounded-md border border-hairline border-s-4 ${TONE_BORDER_CLASS[toast.tone]} bg-canvas p-4 shadow-elevated`}
          >
            <div className="min-w-0 flex-1 text-start">
              <p className="type-body-sm font-semibold text-ink">{toast.title}</p>
              {toast.description && (
                <p className="mt-1 type-caption text-body">{toast.description}</p>
              )}
            </div>
            <Button
              variant="icon"
              onClick={() => dismiss(toast.id)}
              aria-label={t('common.close')}
              className="shrink-0"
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
                <path d="M18 6L6 18M6 6l12 12" />
              </svg>
            </Button>
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  );
}

export function useToast(): ToastContextValue {
  const ctx = useContext(ToastContext);
  if (!ctx) {
    throw new Error('useToast must be used within a ToastProvider');
  }
  return ctx;
}
