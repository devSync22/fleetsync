import { apiClient } from '@/services/apiClient'
import { vehicleClassOf } from '../fareRates'
import { dayLabel, dayTime, fromLocalInput, inSentence, localDay, longDateTime, shortDate, shortDateTime, timeOf, toLocalInput } from '@/lib/localTime'
import type {
  FareLine,
  FareRate,
  OrderDetail,
  OrderEvent,
  OrderListPage,
  OrderListQuery,
  OrderStatus,
  OrderTab,
  PaymentStatus,
  QuotationInfo,
  QuotationInput,
  QuotationLineKind,
  QuotationResponse,
  SentQuotation,
  SubmittedOrder,
  VehicleClass,
} from '../types'

/*
 * The coordinator's order screens, backed by the Orders module (docs/design/orders-module-plan.md §4).
 * The API sends ISO dates, numbers and enum values; this file turns them into the labels the components show,
 * so the components never see the wire format.
 */

const PAGE_SIZE = 20

// ---- What the API sends ------------------------------------------------------

type ApiCargoType = 'pallets' | 'bags' | 'cartons' | 'loose-items'
type ApiQuotationStatus = 'draft' | 'sent' | 'accepted' | 'declined' | 'expired' | 'superseded'

interface ApiQuotationSummary {
  quotationNumber: string
  total: number
  sentAt: string | null
  validUntil: string
  viewCount: number
  lastViewedAt: string | null
}

interface ApiOrderListItem {
  orderNumber: string
  submittedAt: string
  customerName: string
  pickupCity: string
  destinationCity: string
  pickupAt: string
  cargoType: ApiCargoType
  cargoDescription: string
  unitsCount: number
  weightKg: number
  status: OrderStatus
  paymentStatus: PaymentStatus
  quotation: ApiQuotationSummary | null
  tripNumber: string | null
  closedAt: string | null
}

interface ApiOrderList {
  items: ApiOrderListItem[]
  page: number
  pageSize: number
  totalCount: number
  tabCounts: Record<OrderTab, number>
}

interface ApiLine {
  kind: QuotationLineKind
  label: string
  detail: string | null
  amount: number
}

interface ApiCustomer {
  companyName: string
  contactName: string
  contactPhone: string | null
  contactEmail: string
}

interface ApiLocation {
  address: string
  city: string
  contactName: string | null
  contactPhone: string | null
}

interface ApiQuotation {
  quotationNumber: string
  status: ApiQuotationStatus
  vehicleType: VehicleClass
  lines: ApiLine[]
  total: number
  validUntil: string
  messageToCustomer: string | null
  sentAt: string | null
  respondedAt: string | null
  declineReason: string | null
  viewCount: number
  firstViewedAt: string | null
  lastViewedAt: string | null
}

interface ApiDraft {
  vehicleType: VehicleClass
  distanceKm: number | null
  lines: ApiLine[]
  validUntil: string | null
  message: string | null
  savedAt: string
}

interface ApiOrderDetail {
  orderNumber: string
  status: OrderStatus
  paymentStatus: PaymentStatus
  submittedAt: string
  customer: ApiCustomer
  pickup: ApiLocation
  pickupAt: string
  destination: ApiLocation
  deliverBy: string | null
  distanceKm: number | null
  cargo: {
    type: ApiCargoType
    description: string
    weightKg: number
    unitsCount: number
    unitsDetail: string | null
    handling: string | null
    note: string | null
  }
  requiredVehicleType: VehicleClass | null
  draft: ApiDraft | null
  quotation: ApiQuotation | null
  tripNumber: string | null
  closedAt: string | null
  history: { type: string; title: string; detail: string | null; occurredAt: string; tone: OrderEvent['tone'] }[]
}

interface ApiQuotationDetails {
  orderNumber: string
  orderStatus: OrderStatus
  paymentStatus: PaymentStatus
  customer: ApiCustomer
  pickupCity: string
  destinationCity: string
  quotation: ApiQuotation
}

// ---- Calls -------------------------------------------------------------------

export async function getSubmittedOrders(query: OrderListQuery): Promise<OrderListPage> {
  const { data } = await apiClient.get<ApiOrderList>('/orders', {
    params: {
      tab: query.tab,
      search: query.search.trim() || undefined,
      pickupDate: query.pickupDate || undefined,
      payment: query.payment === 'any' ? undefined : query.payment,
      page: query.page,
      pageSize: PAGE_SIZE,
    },
  })
  return { ...data, items: data.items.map(toSubmittedOrder) }
}

export async function getOrderDetail(orderId: string): Promise<OrderDetail> {
  const { data } = await apiClient.get<ApiOrderDetail>(`/orders/${encodeURIComponent(orderId)}`)
  return toOrderDetail(data)
}

export async function getFareRates(): Promise<FareRate[]> {
  const { data } = await apiClient.get<{ vehicleType: VehicleClass; ratePerKm: number }[]>('/orders/fare-rates')
  return data.map((r) => ({ vehicleClass: r.vehicleType, ratePerKm: r.ratePerKm }))
}

export async function saveQuotationDraft(orderId: string, input: QuotationInput): Promise<{ savedAt: string }> {
  const { data } = await apiClient.put<ApiDraft>(`/orders/${encodeURIComponent(orderId)}/quotation/draft`, {
    vehicleType: input.vehicleClass,
    distanceKm: input.distanceKm || null,
    lines: input.lines.map(toApiLine),
    validUntil: input.validUntil ? fromLocalInput(input.validUntil) : null,
    message: input.message.trim() || null,
  })
  return { savedAt: timeOf(data.savedAt) }
}

/** Sends the quotation. Lines left at LKR 0 are not sent, so the customer only sees what they pay for. */
export async function sendQuotation(orderId: string, input: QuotationInput): Promise<SentQuotation> {
  const { data } = await apiClient.post<ApiQuotationDetails>(`/orders/${encodeURIComponent(orderId)}/quotation/send`, {
    vehicleType: input.vehicleClass,
    distanceKm: input.distanceKm,
    lines: input.lines.filter((l) => l.amount > 0).map(toApiLine),
    validUntil: input.validUntil ? fromLocalInput(input.validUntil) : null,
    message: input.message.trim() || null,
  })
  return toSentQuotation(data)
}

export async function getSentQuotation(orderId: string): Promise<SentQuotation> {
  const { data } = await apiClient.get<ApiQuotationDetails>(`/orders/${encodeURIComponent(orderId)}/quotation`)
  return toSentQuotation(data)
}

// ---- Mapping -----------------------------------------------------------------

const unitsLabels: Record<ApiCargoType, string> = { pallets: 'Pallets', bags: 'Bags', cartons: 'Cartons', 'loose-items': 'Items' }

const weightFormatter = new Intl.NumberFormat('en-LK', { maximumFractionDigits: 1 })

/** 6200 → "6.2 t", 800 → "800 kg". */
function weight(kg: number) {
  return kg >= 1000 ? `${weightFormatter.format(kg / 1000)} t` : `${weightFormatter.format(kg)} kg`
}

/** "Delivered 19 Oct, 11:40", "Declined 12 Oct"…; null while the order is open. */
function closedNote(status: OrderStatus, closedAt: string | null): string | null {
  if (!closedAt) return null
  switch (status) {
    case 'completed':
      return `Delivered ${shortDateTime(closedAt)}`
    case 'declined':
      return `Declined ${shortDate(closedAt)}`
    case 'quotation-expired':
      return `Quotation expired ${shortDate(closedAt)}`
    case 'cancelled':
      return `Cancelled ${shortDate(closedAt)}`
    default:
      return null
  }
}

/** "Not opened yet", "Opened today", "Opened 2 times". */
function openedLabel(viewCount: number, lastViewedAt: string | null) {
  if (viewCount === 0 || !lastViewedAt) return 'Not opened yet'
  return viewCount === 1 ? `Opened ${inSentence(dayLabel(lastViewedAt))}` : `Opened ${viewCount} times`
}

/** Minutes left when the quotation expires within 2 hours (the list then shows "Expires in …"), else null. */
function expiresInMinutes(validUntil: string) {
  const minutes = Math.round((Date.parse(validUntil) - Date.now()) / 60_000)
  return minutes > 0 && minutes <= 120 ? minutes : null
}

function toQuotationInfo(q: ApiQuotationSummary | ApiQuotation, vehicleClass?: VehicleClass): QuotationInfo {
  return {
    amount: q.total,
    openedLabel: openedLabel(q.viewCount, q.lastViewedAt),
    expiresInMinutes: expiresInMinutes(q.validUntil),
    vehicleClass,
  }
}

function toSubmittedOrder(o: ApiOrderListItem): SubmittedOrder {
  const unitsLabel = unitsLabels[o.cargoType].toLowerCase()
  return {
    orderId: o.orderNumber,
    // "Today, 10:42" for today's orders; older ones just show the day, as in the frames.
    submittedLabel: localDay(o.submittedAt) === localDay(new Date()) ? dayTime(o.submittedAt) : dayLabel(o.submittedAt),
    customerName: o.customerName,
    route: `${o.pickupCity} → ${o.destinationCity}`,
    routeNote: closedNote(o.status, o.closedAt) ?? `Pickup ${dayTime(o.pickupAt)}`,
    cargo: `${o.cargoDescription} · ${o.unitsCount} ${unitsLabel}`,
    cargoAmount: weight(o.weightKg),
    payment: o.paymentStatus,
    status: o.status,
    quotation: o.quotation ? toQuotationInfo(o.quotation) : null,
    tripId: o.tripNumber,
  }
}

function place(location: ApiLocation) {
  return `${location.address}, ${location.city}`
}

/** "Same day, before 15:00" or "9 Dec, before 12:00"; "—" when the customer gave no deadline. */
function deliverWhen(pickupAt: string, deliverBy: string | null) {
  if (!deliverBy) return '—'
  const day = localDay(deliverBy) === localDay(pickupAt) ? 'Same day' : shortDate(deliverBy)
  return `${day}, before ${timeOf(deliverBy)}`
}

function toFareLine(line: ApiLine, index: number): FareLine {
  return { id: `${line.kind}-${index}`, kind: line.kind, label: line.label, detail: line.detail ?? '', amount: line.amount }
}

function toApiLine(line: FareLine) {
  return { kind: line.kind, label: line.label, detail: line.detail.trim() || null, amount: line.amount }
}

/** The lines a new quotation starts with, filled in from the order's cargo. */
function templateLines(o: ApiOrderDetail): FareLine[] {
  const units = `${o.cargo.unitsCount} ${unitsLabels[o.cargo.type].toLowerCase()}`
  return [
    { id: 'load', kind: 'load', label: 'Load charge', detail: weight(o.cargo.weightKg), amount: 0 },
    { id: 'handling', kind: 'handling', label: 'Loading and unloading', detail: units, amount: 0 },
    { id: 'special', kind: 'special', label: 'Special handling', detail: o.cargo.handling ?? '', amount: 0 },
    { id: 'tolls', kind: 'tolls', label: 'Tolls and fees', detail: '', amount: 0 },
  ]
}

/** Two days from now at 18:00 (browser-local), the default validity of a new quotation. */
function defaultValidUntil() {
  const date = new Date()
  date.setDate(date.getDate() + 2)
  date.setHours(18, 0, 0, 0)
  return toLocalInput(date.toISOString())
}

function toOrderDetail(o: ApiOrderDetail): OrderDetail {
  const contact = [o.customer.contactName, o.customer.contactPhone].filter(Boolean).join(' · ')
  const draft = o.draft
  return {
    orderId: o.orderNumber,
    status: o.status,
    payment: o.paymentStatus,
    customerName: o.customer.companyName,
    submittedLabel: inSentence(dayTime(o.submittedAt)),
    pickupLabel: shortDateTime(o.pickupAt),
    customer: { contact, email: o.customer.contactEmail, customerSince: null },
    route: {
      pickupPlace: place(o.pickup),
      pickupWhen: longDateTime(o.pickupAt),
      destinationPlace: place(o.destination),
      destinationWhen: deliverWhen(o.pickupAt, o.deliverBy),
      distanceKm: o.distanceKm,
    },
    cargo: {
      type: o.cargo.description,
      weight: weight(o.cargo.weightKg),
      unitsLabel: unitsLabels[o.cargo.type],
      units: [`${o.cargo.unitsCount} ${unitsLabels[o.cargo.type].toLowerCase()}`, o.cargo.unitsDetail].filter(Boolean).join(' · '),
      handling: o.cargo.handling ?? '—',
      note: o.cargo.note,
    },
    estimate: {
      vehicleClass: draft?.vehicleType ?? o.requiredVehicleType ?? 'heavy-9',
      distanceKm: draft?.distanceKm ?? o.distanceKm,
      lines: draft ? draft.lines.map(toFareLine) : templateLines(o),
      validUntil: draft ? (draft.validUntil ? toLocalInput(draft.validUntil) : '') : defaultValidUntil(),
      message: draft?.message ?? '',
      savedAt: draft ? timeOf(draft.savedAt) : null,
    },
    quotation: o.quotation ? toQuotationInfo(o.quotation, o.quotation.vehicleType) : null,
    tripId: o.tripNumber,
    history: o.history.map((e, i) => ({
      id: `${e.type}-${i}`,
      title: e.title,
      detail: e.detail ?? undefined,
      when: dayTime(e.occurredAt),
      tone: e.tone,
    })),
    closedNote: closedNote(o.status, o.closedAt),
  }
}

function initials(name: string) {
  return name
    .replace(/^Dr\.\s*/, '')
    .split(/\s+/)
    .map((part) => part[0])
    .join('')
    .slice(0, 2)
    .toUpperCase()
}

/** How the customer has answered, from the order's status and the quotation's. */
function toResponse(d: ApiQuotationDetails): QuotationResponse {
  const q = d.quotation
  switch (q.status) {
    case 'accepted': {
      const paid = d.paymentStatus === 'paid' || d.paymentStatus === 'refunded'
      const payment = paid ? 'paid by card' : d.paymentStatus === 'payment-failed' ? 'the card payment failed' : 'waiting for payment'
      return { status: 'accepted', paid, note: `Accepted ${inSentence(dayTime(q.respondedAt ?? q.validUntil))} · ${payment}` }
    }
    case 'declined':
      return { status: 'declined', reason: q.declineReason ?? '', note: `Declined ${inSentence(dayTime(q.respondedAt ?? q.validUntil))}` }
    case 'expired':
      return { status: 'expired', note: `Expired ${shortDateTime(q.validUntil)} without an answer` }
    default: {
      const opened = q.viewCount > 0 && q.lastViewedAt ? `Opened ${inSentence(dayTime(q.lastViewedAt))}, not answered yet` : 'Not opened yet'
      return { status: 'awaiting', note: opened }
    }
  }
}

function toSentQuotation(d: ApiQuotationDetails): SentQuotation {
  const q = d.quotation
  return {
    orderId: d.orderNumber,
    customerName: d.customer.companyName,
    contactName: d.customer.contactName,
    contactInitials: initials(d.customer.contactName),
    route: `${d.pickupCity} → ${d.destinationCity}`,
    vehicleLabel: vehicleClassOf(q.vehicleType).label,
    lines: q.lines.map(toFareLine),
    total: q.total,
    validUntilLabel: longDateTime(q.validUntil),
    sentAt: q.sentAt ? dayTime(q.sentAt) : '—',
    message: q.messageToCustomer ?? '',
    delivery: { email: 'delivered', account: q.viewCount > 0 ? 'opened' : 'not-opened' },
    response: toResponse(d),
  }
}
