import { useId, type InputHTMLAttributes } from 'react';

export interface TextInputProps extends InputHTMLAttributes<HTMLInputElement> {
  label: string;
  error?: string | null;
  hint?: string;
  id?: string;
}

export function TextInput({
  label,
  error,
  hint,
  id,
  className = '',
  ...rest
}: TextInputProps) {
  const generatedId = useId();
  const inputId = id ?? generatedId;
  const errorId = `${inputId}-error`;
  const hintId = `${inputId}-hint`;
  const hasError = Boolean(error);

  const describedBy = [hasError ? errorId : null, hint && !hasError ? hintId : null]
    .filter(Boolean)
    .join(' ') || undefined;

  return (
    <div className="flex flex-col gap-1.5 min-w-0">
      <label htmlFor={inputId} className="type-body-sm font-medium text-ink text-start">
        {label}
      </label>
      <input
        id={inputId}
        aria-invalid={hasError ? 'true' : undefined}
        aria-describedby={describedBy}
        className={`min-h-[44px] w-full rounded-md border bg-canvas px-3 py-2 type-body-sm text-ink placeholder:text-muted focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-offset-1 disabled:bg-surface-card disabled:text-muted ${
          hasError
            ? 'border-error focus-visible:ring-error'
            : 'border-hairline focus-visible:ring-primary'
        } ${className}`.trim()}
        {...rest}
      />
      {hint && !hasError && (
        <p id={hintId} className="type-caption text-muted text-start">
          {hint}
        </p>
      )}
      {hasError && (
        <p id={errorId} aria-live="polite" className="type-caption text-[#991b1b] text-start">
          {error}
        </p>
      )}
    </div>
  );
}
