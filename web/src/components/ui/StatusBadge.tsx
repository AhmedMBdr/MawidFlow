import { useTranslation } from 'react-i18next';
import type { components } from '../../api/schema';

type AppointmentStatus = components['schemas']['AppointmentStatus'];
type PaymentStatus = components['schemas']['PaymentStatus'];
type NotificationStatus = components['schemas']['NotificationStatus'];

export type StatusBadgeProps =
  | { kind: 'appointment'; status: AppointmentStatus; className?: string }
  | { kind: 'payment'; status: PaymentStatus; className?: string }
  | { kind: 'notification'; status: NotificationStatus; className?: string };

const APPOINTMENT_CLASSES: Record<AppointmentStatus, string> = {
  Pending: 'mwf-badge-appt-pending',
  Confirmed: 'mwf-badge-appt-confirmed',
  CheckedIn: 'mwf-badge-appt-checkedin',
  Completed: 'mwf-badge-appt-completed',
  Cancelled: 'mwf-badge-appt-cancelled',
  NoShow: 'mwf-badge-appt-noshow',
};

const PAYMENT_CLASSES: Record<PaymentStatus, string> = {
  Unpaid: 'mwf-badge-pay-unpaid',
  DepositPaid: 'mwf-badge-pay-depositpaid',
  PaidAtDesk: 'mwf-badge-pay-paidatdesk',
};

const NOTIFICATION_CLASSES: Record<NotificationStatus, string> = {
  Pending: 'mwf-badge-notif-pending',
  Sent: 'mwf-badge-notif-sent',
  Failed: 'mwf-badge-notif-failed',
  Suppressed: 'mwf-badge-notif-suppressed',
  Generated: 'mwf-badge-notif-generated',
  Opened: 'mwf-badge-notif-opened',
};

export function StatusBadge(props: StatusBadgeProps) {
  const { t } = useTranslation();

  let badgeClass = '';
  let showDot = false;

  if (props.kind === 'appointment') {
    badgeClass = APPOINTMENT_CLASSES[props.status];
    showDot = props.status !== 'Cancelled';
  } else if (props.kind === 'payment') {
    badgeClass = PAYMENT_CLASSES[props.status];
  } else {
    badgeClass = NOTIFICATION_CLASSES[props.status];
  }

  const label = t(`status.${props.kind}.${props.status}`);

  return (
    <span className={`mwf-badge ${badgeClass} ${props.className ?? ''}`.trim()}>
      {showDot && <span className="mwf-badge-dot" aria-hidden="true" />}
      <span>{label}</span>
    </span>
  );
}
