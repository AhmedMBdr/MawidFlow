import type { ButtonHTMLAttributes } from 'react';

export interface SlotButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  selected?: boolean;
  timeLabel: string;
}

export function SlotButton({
  selected = false,
  timeLabel,
  type = 'button',
  className = '',
  ...rest
}: SlotButtonProps) {
  const stateClasses = selected
    ? 'bg-primary text-on-primary border-primary hover:bg-primary-active active:bg-primary-active'
    : 'bg-canvas text-ink border-hairline hover:border-primary hover:bg-primary-soft active:bg-primary-soft';

  return (
    <button
      type={type}
      aria-pressed={selected}
      className={`inline-flex items-center justify-center rounded-md border px-3 py-2 type-button tabular-nums min-h-[44px] min-w-[44px] transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2 disabled:bg-primary-disabled disabled:text-muted disabled:border-hairline ${stateClasses} ${className}`.trim()}
      {...rest}
    >
      {timeLabel}
    </button>
  );
}
