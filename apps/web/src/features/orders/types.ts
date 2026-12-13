/**
 * Where an order is in its life (the STATUS column). Same values as the API (Orders module plan §3), and the
 * customer side uses the same names.
 */
export type OrderStatus =
  | 'pending-review'
  | 'quoted'
  | 'accepted'
  | 'trip-scheduled'
  | 'in-progress'
  | 'completed'
  | 'declined'
  | 'quotation-expired'
  | 'cancelled'

/** The customer's side of the money (the PAYMENT column). */
export type PaymentStatus = 'not-due' | 'awaiting-payment' | 'paid' | 'payment-failed' | 'refunded' | 'no-payment'

export interface QuotationInfo {
  amount: number
  /** "Opened 2 times", "Not opened yet". */
  openedLabel: string
  /** Set when the quotation expires within 2 hours. */
  expiresInMinutes: number | null
  /** The vehicle type the quotation was priced for (order details only). */
  vehicleClass?: VehicleClass
}

/** One row of the Submitted orders table. */
export interface SubmittedOrder {
  orderId: string
  submittedLabel: string
  customerName: string
  route: string
  /** "Pickup 21 Oct, 08:00", or for closed orders what happened ("Delivered 19 Oct, 11:40"). */
  routeNote: string
  cargo: string
  cargoAmount: string
  payment: PaymentStatus
  status: OrderStatus
  quotation: QuotationInfo | null
  tripId: string | null
}

/** Tabs of the Submitted orders page; also the `?status=` URL value and the API's `tab`. */
export type OrderTab = 'all-open' | 'needs-quotation' | 'quoted' | 'ready-for-trip' | 'closed'

/** What the Submitted orders page asks the API for. */
export interface OrderListQuery {
  tab: OrderTab
  search: string
  /** A Sri Lankan calendar day, "2026-12-08", or '' for any day. */
  pickupDate: string
  payment: PaymentStatus | 'any'
  /** 1-based. */
  page: number
}

/** One page of the active tab, plus the count on every tab for the same filters. */
export interface OrderListPage {
  items: SubmittedOrder[]
  page: number
  pageSize: number
  totalCount: number
  tabCounts: Record<OrderTab, number>
}

/** What a quotation line charges for. The API prices `distance` itself; the others are typed by the coordinator. */
export type QuotationLineKind = 'distance' | 'load' | 'handling' | 'special' | 'tolls' | 'other'

export interface FareLine {
  id: string
  kind: QuotationLineKind
  label: string
  detail: string
  amount: number
}

export type VehicleClass = 'light-5' | 'heavy-9' | 'heavy-14'

/** LKR per km for one vehicle type (GET /api/orders/fare-rates). */
export interface FareRate {
  vehicleClass: VehicleClass
  ratePerKm: number
}

/** Everything the "Review order" page shows about one order. */
export interface OrderDetail {
  orderId: string
  status: OrderStatus
  payment: PaymentStatus
  customerName: string
  submittedLabel: string
  pickupLabel: string
  /** `customerSince` is null until the API can say it (it comes from the Auth module). */
  customer: { contact: string; email: string; customerSince: string | null }
  route: {
    pickupPlace: string
    pickupWhen: string
    destinationPlace: string
    destinationWhen: string
    /** Entered by the coordinator while quoting; null before that. */
    distanceKm: number | null
  }
  cargo: {
    type: string
    weight: string
    /** "Pallets", "Bags", "Cartons", "Items". */
    unitsLabel: string
    units: string
    handling: string
    note: string | null
  }
  /** Starting point for the fare estimation form: the saved draft, or an empty template. */
  estimate: {
    vehicleClass: VehicleClass
    distanceKm: number | null
    /** The hand-priced lines only; the distance charge is always calculated. */
    lines: FareLine[]
    /** `datetime-local` value, e.g. "2026-12-08T18:00", or ''. */
    validUntil: string
    message: string
    /** "10:42" when a draft was saved, otherwise null. */
    savedAt: string | null
  }
  quotation: QuotationInfo | null
  tripId: string | null
  /** What has happened to the order so far, oldest first. */
  history: OrderEvent[]
  /** "Delivered 19 Oct, 11:40", "Declined 12 Oct" — set once the order is closed. */
  closedNote: string | null
}

export interface OrderEvent {
  id: string
  title: string
  detail?: string
  when: string
  tone: 'neutral' | 'accent' | 'info' | 'success' | 'pending' | 'danger'
}

/** How the customer has answered a quotation. */
export type QuotationResponse =
  | { status: 'awaiting'; note: string }
  | { status: 'accepted'; note: string; paid: boolean }
  | { status: 'declined'; note: string; reason: string }
  | { status: 'expired'; note: string }

/** What the fare estimation form saves or sends. */
export interface QuotationInput {
  vehicleClass: VehicleClass
  distanceKm: number | null
  /** Hand-priced lines only. */
  lines: FareLine[]
  /** `datetime-local` value, or '' while it is still a draft. */
  validUntil: string
  message: string
}

/** What the "Quotation sent" page shows. */
export interface SentQuotation {
  orderId: string
  customerName: string
  contactName: string
  contactInitials: string
  route: string
  vehicleLabel: string
  lines: FareLine[]
  total: number
  validUntilLabel: string
  /** "Today, 11:20" or "17 Oct, 15:10". */
  sentAt: string
  message: string
  delivery: { email: 'delivered' | 'not-opened'; account: 'opened' | 'not-opened' }
  response: QuotationResponse
}
