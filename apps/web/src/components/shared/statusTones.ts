/** Status Badge tones from the Style Guide — one colour per meaning. */
export type StatusTone = 'neutral' | 'pending' | 'accent' | 'info' | 'success' | 'danger'

/**
 * Every domain status the app shows, mapped to its badge label and tone.
 * Add new statuses here so the colour stays consistent across screens.
 */
export const statusMeta = {
  // neutral — inactive / draft / off duty
  draft: { label: 'Draft', tone: 'neutral' },
  inactive: { label: 'Inactive', tone: 'neutral' },
  'off-duty': { label: 'Off duty', tone: 'neutral' },
  'not-due': { label: 'Not due yet', tone: 'neutral' },
  'no-payment': { label: 'No payment', tone: 'neutral' },
  'quotation-expired': { label: 'Quotation expired', tone: 'neutral' },
  declined: { label: 'Declined by customer', tone: 'neutral' },
  'quote-declined': { label: 'Quote declined', tone: 'neutral' },
  busy: { label: 'Busy', tone: 'neutral' },
  refunded: { label: 'Refunded', tone: 'neutral' },
  'not-suitable': { label: 'Not suitable', tone: 'neutral' },
  deactivated: { label: 'Deactivated', tone: 'neutral' },
  applied: { label: 'Applied', tone: 'neutral' },
  retired: { label: 'Retired', tone: 'neutral' },
  // pending — pending / due soon
  pending: { label: 'Pending', tone: 'pending' },
  'pending-review': { label: 'Pending review', tone: 'pending' },
  'awaiting-payment': { label: 'Awaiting payment', tone: 'pending' },
  'due-soon': { label: 'Due soon', tone: 'pending' },
  'service-soon': { label: 'Service soon', tone: 'pending' },
  'not-opened': { label: 'Not opened', tone: 'pending' },
  maintenance: { label: 'Maintenance', tone: 'pending' },
  // Admin → Vehicles draws a vehicle in the workshop amber.
  'in-maintenance': { label: 'In maintenance', tone: 'pending' },
  // Fleet module's stored vehicle status (KAN-233).
  'under-maintenance': { label: 'Under maintenance', tone: 'pending' },
  // accent — assigned / quoted / scheduled
  quoted: { label: 'Quoted', tone: 'accent' },
  assigned: { label: 'Assigned', tone: 'accent' },
  scheduled: { label: 'Scheduled', tone: 'accent' },
  'trip-scheduled': { label: 'Trip scheduled', tone: 'accent' },
  sent: { label: 'Sent', tone: 'accent' },
  changed: { label: 'Changed', tone: 'accent' },
  // info — on trip / in progress / accepted
  'in-progress': { label: 'In progress', tone: 'info' },
  'on-trip': { label: 'On trip', tone: 'info' },
  'trip-in-progress': { label: 'Trip in progress', tone: 'info' },
  delivered: { label: 'Delivered', tone: 'info' },
  'password-changed': { label: 'Password changed', tone: 'info' },
  accepted: { label: 'Accepted', tone: 'info' },
  // success — active / completed / paid
  active: { label: 'Active', tone: 'success' },
  available: { label: 'Available', tone: 'success' },
  free: { label: 'Free', tone: 'success' },
  completed: { label: 'Completed', tone: 'success' },
  paid: { label: 'Paid', tone: 'success' },
  opened: { label: 'Opened', tone: 'success' },
  'trip-created': { label: 'Trip created', tone: 'success' },
  approved: { label: 'Approved', tone: 'success' },
  success: { label: 'Success', tone: 'success' },
  valid: { label: 'Valid', tone: 'success' },
  'signed-in': { label: 'Success', tone: 'success' },
  'this-device': { label: 'This device', tone: 'success' },
  // danger — overdue / failed / suspended / cancelled
  overdue: { label: 'Overdue', tone: 'danger' },
  'payment-failed': { label: 'Payment failed', tone: 'danger' },
  failed: { label: 'Failed', tone: 'danger' },
  suspended: { label: 'Suspended', tone: 'danger' },
  'out-of-service': { label: 'Out of service', tone: 'danger' },
  cancelled: { label: 'Cancelled', tone: 'danger' },
  'trip-cancelled': { label: 'Trip cancelled', tone: 'danger' },
  rejected: { label: 'Rejected', tone: 'danger' },
  blocked: { label: 'Blocked', tone: 'danger' },
  'licence-expired': { label: 'Licence expired', tone: 'danger' },
  'wrong-password': { label: 'Wrong password', tone: 'danger' },
} as const satisfies Record<string, { label: string; tone: StatusTone }>

export type DomainStatus = keyof typeof statusMeta
