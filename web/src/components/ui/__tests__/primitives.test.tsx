import { useState, type ReactElement } from 'react';
import { describe, expect, it, vi, beforeEach } from 'vitest';
import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { I18nextProvider } from 'react-i18next';
import i18n, { initI18n } from '../../../i18n';
import type { components } from '../../../api/schema';
import { Button } from '../Button';
import { SlotButton } from '../SlotButton';
import { TextInput } from '../TextInput';
import { StatusBadge } from '../StatusBadge';
import { ModalDialog } from '../ModalDialog';
import { ToastProvider, useToast } from '../Toast';
import { EmptyState } from '../EmptyState';
import { ColdStartSkeleton } from '../ColdStartSkeleton';

type AppointmentStatus = components['schemas']['AppointmentStatus'];
type PaymentStatus = components['schemas']['PaymentStatus'];
type NotificationStatus = components['schemas']['NotificationStatus'];

function renderWithI18n(ui: ReactElement) {
  return render(<I18nextProvider i18n={i18n}>{ui}</I18nextProvider>);
}

describe('UI Primitives', () => {
  beforeEach(() => {
    initI18n('en');
  });

  describe('Button', () => {
    it('applies 44px touch targets across variants and uses bg-primary for primary without #111111', () => {
      const { rerender } = renderWithI18n(<Button variant="primary">Book now</Button>);
      const primary = screen.getByRole('button', { name: 'Book now' });
      expect(primary).toHaveClass('min-h-[44px]', 'min-w-[44px]', 'bg-primary', 'text-on-primary');
      expect(primary.className).not.toContain('#111111');

      rerender(
        <I18nextProvider i18n={i18n}>
          <Button variant="secondary">Cancel</Button>
        </I18nextProvider>,
      );
      const secondary = screen.getByRole('button', { name: 'Cancel' });
      expect(secondary).toHaveClass('min-h-[44px]', 'min-w-[44px]');

      rerender(
        <I18nextProvider i18n={i18n}>
          <Button variant="icon" aria-label="Close">
            <svg aria-hidden="true" viewBox="0 0 24 24" />
          </Button>
        </I18nextProvider>,
      );
      const iconBtn = screen.getByRole('button', { name: 'Close' });
      expect(iconBtn).toHaveClass('min-h-[44px]', 'min-w-[44px]');
    });

    it('disables button and sets aria-busy="true" when loading', () => {
      renderWithI18n(<Button loading>Submitting</Button>);
      const btn = screen.getByRole('button', { name: 'Submitting' });
      expect(btn).toBeDisabled();
      expect(btn).toHaveAttribute('aria-busy', 'true');
    });
  });

  describe('SlotButton', () => {
    it('applies tabular-nums and 44px touch target, and sets aria-pressed + bg-primary when selected', () => {
      const { rerender } = renderWithI18n(<SlotButton timeLabel="09:30" selected={false} />);
      const unselected = screen.getByRole('button', { name: '09:30' });
      expect(unselected).toHaveClass('tabular-nums', 'min-h-[44px]', 'min-w-[44px]');
      expect(unselected).toHaveAttribute('aria-pressed', 'false');
      expect(unselected).not.toHaveClass('bg-primary');

      rerender(
        <I18nextProvider i18n={i18n}>
          <SlotButton timeLabel="09:30" selected />
        </I18nextProvider>,
      );
      const selected = screen.getByRole('button', { name: '09:30' });
      expect(selected).toHaveAttribute('aria-pressed', 'true');
      expect(selected).toHaveClass('bg-primary', 'text-on-primary');
    });
  });

  describe('TextInput', () => {
    it('links label htmlFor to input id, applies min-h-[44px], and wires error accessibility attributes', () => {
      const { rerender } = renderWithI18n(
        <TextInput label="Phone number" hint="Include country code" />,
      );
      const input = screen.getByLabelText('Phone number');
      expect(input).toHaveClass('min-h-[44px]');
      expect(input).not.toHaveAttribute('aria-invalid', 'true');
      expect(screen.getByText('Include country code')).toBeInTheDocument();

      rerender(
        <I18nextProvider i18n={i18n}>
          <TextInput id="phone-field" label="Phone number" hint="Include country code" error="Invalid phone format" />
        </I18nextProvider>,
      );
      const errored = screen.getByLabelText('Phone number');
      expect(errored).toHaveAttribute('id', 'phone-field');
      expect(errored).toHaveAttribute('aria-invalid', 'true');
      expect(errored).toHaveClass('border-error');
      const describedBy = errored.getAttribute('aria-describedby');
      expect(describedBy).toBe('phone-field-error');
      const errorEl = document.getElementById(describedBy!);
      expect(errorEl).toHaveTextContent('Invalid phone format');
      expect(errorEl).toHaveAttribute('aria-live', 'polite');
    });
  });

  describe('StatusBadge', () => {
    it('renders all 15 enum values with exact .mwf-badge-* classes and localized labels', () => {
      const cases: Array<
        | { kind: 'appointment'; status: AppointmentStatus; cssClass: string; expectedLabel: string; hasDot: boolean }
        | { kind: 'payment'; status: PaymentStatus; cssClass: string; expectedLabel: string; hasDot: boolean }
        | { kind: 'notification'; status: NotificationStatus; cssClass: string; expectedLabel: string; hasDot: boolean }
      > = [
        { kind: 'appointment', status: 'Pending', cssClass: 'mwf-badge-appt-pending', expectedLabel: 'Pending', hasDot: true },
        { kind: 'appointment', status: 'Confirmed', cssClass: 'mwf-badge-appt-confirmed', expectedLabel: 'Confirmed', hasDot: true },
        { kind: 'appointment', status: 'CheckedIn', cssClass: 'mwf-badge-appt-checkedin', expectedLabel: 'Checked in', hasDot: true },
        { kind: 'appointment', status: 'Completed', cssClass: 'mwf-badge-appt-completed', expectedLabel: 'Completed', hasDot: true },
        { kind: 'appointment', status: 'Cancelled', cssClass: 'mwf-badge-appt-cancelled', expectedLabel: 'Cancelled', hasDot: false },
        { kind: 'appointment', status: 'NoShow', cssClass: 'mwf-badge-appt-noshow', expectedLabel: 'No-show', hasDot: true },
        { kind: 'payment', status: 'Unpaid', cssClass: 'mwf-badge-pay-unpaid', expectedLabel: 'Unpaid', hasDot: false },
        { kind: 'payment', status: 'DepositPaid', cssClass: 'mwf-badge-pay-depositpaid', expectedLabel: 'Deposit paid', hasDot: false },
        { kind: 'payment', status: 'PaidAtDesk', cssClass: 'mwf-badge-pay-paidatdesk', expectedLabel: 'Paid at desk', hasDot: false },
        { kind: 'notification', status: 'Pending', cssClass: 'mwf-badge-notif-pending', expectedLabel: 'Pending', hasDot: false },
        { kind: 'notification', status: 'Sent', cssClass: 'mwf-badge-notif-sent', expectedLabel: 'Sent', hasDot: false },
        { kind: 'notification', status: 'Failed', cssClass: 'mwf-badge-notif-failed', expectedLabel: 'Failed', hasDot: false },
        { kind: 'notification', status: 'Suppressed', cssClass: 'mwf-badge-notif-suppressed', expectedLabel: 'Suppressed', hasDot: false },
        { kind: 'notification', status: 'Generated', cssClass: 'mwf-badge-notif-generated', expectedLabel: 'Generated', hasDot: false },
        { kind: 'notification', status: 'Opened', cssClass: 'mwf-badge-notif-opened', expectedLabel: 'Opened', hasDot: false },
      ];

      expect(cases).toHaveLength(15);

      for (const item of cases) {
        const props =
          item.kind === 'appointment'
            ? { kind: 'appointment' as const, status: item.status }
            : item.kind === 'payment'
              ? { kind: 'payment' as const, status: item.status }
              : { kind: 'notification' as const, status: item.status };

        const { container, unmount } = renderWithI18n(<StatusBadge {...props} />);
        const badge = container.querySelector('.mwf-badge');
        expect(badge).toBeInTheDocument();
        expect(badge).toHaveClass(item.cssClass);
        expect(badge).toHaveTextContent(item.expectedLabel);
        expect(badge?.textContent).not.toContain('status.');
        const dot = container.querySelector('.mwf-badge-dot');
        if (item.hasDot) {
          expect(dot).toBeInTheDocument();
        } else {
          expect(dot).not.toBeInTheDocument();
        }
        unmount();
      }
    });
  });

  describe('ModalDialog', () => {
    it('renders dialog semantics, closes on Escape and close button, traps focus, and restores focus on close', async () => {
      const user = userEvent.setup();

      function ModalHarness() {
        const [open, setOpen] = useState(false);
        return (
          <div>
            <button type="button" onClick={() => setOpen(true)}>
              Open modal
            </button>
            <ModalDialog
              open={open}
              onClose={() => setOpen(false)}
              title="Confirm action"
              description="Review details before continuing."
            >
              <button type="button">First action</button>
              <button type="button">Second action</button>
            </ModalDialog>
          </div>
        );
      }

      renderWithI18n(<ModalHarness />);
      const trigger = screen.getByRole('button', { name: 'Open modal' });
      trigger.focus();
      expect(trigger).toHaveFocus();

      await user.click(trigger);

      const dialog = screen.getByRole('dialog');
      expect(dialog).toHaveAttribute('aria-modal', 'true');
      const labelledBy = dialog.getAttribute('aria-labelledby');
      expect(labelledBy).toBeTruthy();
      expect(document.getElementById(labelledBy!)).toHaveTextContent('Confirm action');

      const closeBtn = screen.getByRole('button', { name: 'Close' });
      expect(closeBtn).toHaveClass('min-h-[44px]', 'min-w-[44px]');
      const firstAction = screen.getByRole('button', { name: 'First action' });
      const secondAction = screen.getByRole('button', { name: 'Second action' });

      // Focus starts on first focusable element inside the dialog (closeBtn)
      expect(closeBtn).toHaveFocus();

      // Shift+Tab from first focusable wraps to last focusable (secondAction)
      await user.tab({ shift: true });
      expect(secondAction).toHaveFocus();

      // Tab from last focusable wraps back to first focusable (closeBtn)
      await user.tab();
      expect(closeBtn).toHaveFocus();

      // Tab moves forward through focusable controls
      await user.tab();
      expect(firstAction).toHaveFocus();

      // Escape closes modal and restores focus to trigger
      fireEvent.keyDown(document, { key: 'Escape' });
      await waitFor(() => {
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
      });
      expect(trigger).toHaveFocus();

      // Re-open and close via close button
      await user.click(trigger);
      expect(screen.getByRole('dialog')).toBeInTheDocument();
      await user.click(screen.getByRole('button', { name: 'Close' }));
      await waitFor(() => {
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
      });
      expect(trigger).toHaveFocus();
    });
  });

  describe('ToastProvider & useToast', () => {
    it('renders status and alert toasts with logical border-s-4 and dismisses on click', async () => {
      const user = userEvent.setup();

      function ToastTrigger() {
        const { notify } = useToast();
        return (
          <div>
            <button
              type="button"
              onClick={() => notify({ tone: 'success', title: 'Saved', description: 'Changes stored.' })}
            >
              Trigger success
            </button>
            <button
              type="button"
              onClick={() => notify({ tone: 'error', title: 'Failed', description: 'Try again.' })}
            >
              Trigger error
            </button>
          </div>
        );
      }

      const { container } = renderWithI18n(
        <ToastProvider>
          <ToastTrigger />
        </ToastProvider>,
      );

      expect(container.querySelector('.toast-region')).toBeInTheDocument();

      await user.click(screen.getByRole('button', { name: 'Trigger success' }));
      const statusToast = screen.getByRole('status');
      expect(statusToast).toHaveTextContent('Saved');
      expect(statusToast).toHaveTextContent('Changes stored.');
      expect(statusToast).toHaveClass('border-s-4', 'border-s-success');

      await user.click(screen.getByRole('button', { name: 'Trigger error' }));
      const alertToast = screen.getByRole('alert');
      expect(alertToast).toHaveTextContent('Failed');
      expect(alertToast).toHaveClass('border-s-4', 'border-s-error');

      const dismissButtons = screen.getAllByRole('button', { name: 'Close' });
      expect(dismissButtons[0]).toHaveClass('min-h-[44px]', 'min-w-[44px]');
      await user.click(dismissButtons[0]);
      expect(screen.queryByRole('status')).not.toBeInTheDocument();
    });
  });

  describe('EmptyState & ColdStartSkeleton', () => {
    it('renders EmptyState title, description, and optional action', () => {
      const onAction = vi.fn();
      renderWithI18n(
        <EmptyState
          title="No appointments"
          description="Try another date."
          action={<Button onClick={onAction}>Reset</Button>}
        />,
      );
      expect(screen.getByText('No appointments')).toBeInTheDocument();
      expect(screen.getByText('Try another date.')).toBeInTheDocument();
      expect(screen.getByRole('button', { name: 'Reset' })).toBeInTheDocument();
    });

    it('renders nothing when ColdStartSkeleton visible=false and localized banner + skeleton bars when visible=true', () => {
      const { container, rerender } = renderWithI18n(<ColdStartSkeleton visible={false} />);
      expect(container).toBeEmptyDOMElement();

      rerender(
        <I18nextProvider i18n={i18n}>
          <ColdStartSkeleton visible />
        </I18nextProvider>,
      );
      expect(screen.getByText('Waking up the server…')).toBeInTheDocument();
      expect(
        screen.getByText('Free-tier cold start can take a few seconds. Retrying automatically…'),
      ).toBeInTheDocument();
      const pulsingBlocks = container.querySelectorAll('.animate-pulse');
      expect(pulsingBlocks.length).toBeGreaterThan(0);
      pulsingBlocks.forEach((el) => {
        expect(el).toHaveClass('motion-reduce:animate-none');
      });
    });
  });
});
