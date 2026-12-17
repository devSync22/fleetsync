import { beforeEach, describe, expect, it, vi } from 'vitest'
import { apiClient } from '@/services/apiClient'
import { isPersonFree, peakInWindow, personLabel, scheduleDates, timeWindows } from '../schedule'
import type { ScheduledPerson } from '../types'
import { type ApiAvailabilityDay, type ApiDayBooking, getDaySchedule } from './availabilityApi'

vi.mock('@/services/apiClient', async (importOriginal) => {
  const original = await importOriginal<typeof import('@/services/apiClient')>()
  return { ...original, apiClient: { get: vi.fn() } }
})

const get = vi.mocked(apiClient.get)

const trip = (label: string, startTime: string, endTime: string): ApiDayBooking => ({
  kind: 'trip',
  label,
  tripNumber: label,
  tripStatus: 'assigned',
  start: `2026-12-16T${startTime}:00+05:30`,
  end: `2026-12-16T${endTime}:00+05:30`,
  startTime,
  endTime,
})

const day: ApiAvailabilityDay = {
  date: '2026-12-16',
  dayStart: '2026-12-15T18:30:00Z',
  dayEnd: '2026-12-16T18:30:00Z',
  turnaroundMinutes: 60,
  maxTripsPerMechanic: 3,
  vehicles: [
    {
      vehicleId: 'v1', plate: 'WP CAB-4521', model: 'Isuzu Forward', vehicleType: 'heavy-9', capacityTonnes: 9,
      homeBase: 'Kandy', status: 'available', bookings: [trip('TRP-2301', '07:00', '12:30')],
    },
    {
      vehicleId: 'v2', plate: 'NW LE-7730', model: 'Ecomet', vehicleType: 'heavy-14', capacityTonnes: 14,
      homeBase: 'Colombo', status: 'under-maintenance',
      bookings: [{ ...trip('Service', '00:00', '24:00'), kind: 'service', tripNumber: null, tripStatus: null }],
    },
  ],
  drivers: [
    {
      userId: 'd1', fullName: 'Kasun Jayasinghe', initials: 'KJ', licenceClass: 'heavy', licenceExpiry: '2028-01-01',
      licenceValid: true, bookings: [trip('TRP-2301', '07:00', '12:30')],
    },
    {
      userId: 'd2', fullName: 'Saman Silva', initials: 'SS', licenceClass: 'light-lorry', licenceExpiry: '2026-01-01',
      licenceValid: false, bookings: [],
    },
  ],
  mechanics: [
    {
      userId: 'm1', fullName: 'Chaminda Fernando', initials: 'CF', peakOverlappingTrips: 2,
      bookings: [trip('TRP-2301', '07:00', '12:30'), trip('TRP-2302', '09:00', '15:00')],
    },
  ],
}

const window0814 = timeWindows.find((w) => w.id === '08-14')!
const window1520 = timeWindows.find((w) => w.id === '14-20')!

beforeEach(() => get.mockReset())

describe('getDaySchedule', () => {
  it('asks for the day and maps vehicles, drivers and mechanics', async () => {
    get.mockResolvedValueOnce({ data: day })

    const schedule = await getDaySchedule('2026-12-16')

    expect(get).toHaveBeenCalledWith('/availability/day', { params: { date: '2026-12-16' } })
    expect(schedule.vehicles[0]).toMatchObject({ id: 'v1', plate: 'WP CAB-4521', homeBase: 'Kandy' })
    expect(schedule.vehicles[0].bookings).toEqual([{ kind: 'trip', label: 'TRP-2301', start: '07:00', end: '12:30' }])
    expect(schedule.vehicles[1].bookings[0]).toMatchObject({ kind: 'service', start: '00:00', end: '24:00' })
    expect(schedule.drivers[0]).toMatchObject({ detail: 'Heavy vehicle licence', capacity: 1, blocked: null })
    expect(schedule.drivers[1]).toMatchObject({ blocked: 'Licence expired' })
    expect(schedule.mechanics[0]).toMatchObject({ capacity: 3, detail: 'Up to 2 of 3 trips at once today' })
  })
})

describe('schedule rules', () => {
  const person = (bookings: { start: string; end: string }[], capacity = 1, blocked: string | null = null): ScheduledPerson => ({
    id: 'p', name: 'P', initials: 'P', detail: '', bookings, capacity, blocked,
  })

  it('counts the most bookings at once inside the window, end and start at the same minute not overlapping', () => {
    const bookings = [
      { start: '07:00', end: '10:00' },
      { start: '09:00', end: '12:00' },
      { start: '10:00', end: '11:00' },
    ]
    expect(peakInWindow(bookings, window0814)).toBe(2)
    expect(peakInWindow(bookings, window1520)).toBe(0)
  })

  it('treats a driver as busy for any overlap and a mechanic only at the limit', () => {
    const twoTrips = [
      { start: '07:00', end: '12:30' },
      { start: '09:00', end: '15:00' },
    ]
    expect(isPersonFree(person(twoTrips), window0814)).toBe(false)
    expect(isPersonFree(person(twoTrips, 3), window0814)).toBe(true)
    expect(personLabel(person(twoTrips, 3), window0814)).toBe('2 of 3 trips in window')
    expect(personLabel(person(twoTrips, 2), window0814)).toBe('Fully booked · 2 of 2 trips')
  })

  it('never offers a blocked person', () => {
    const blocked = person([], 1, 'Licence expired')
    expect(isPersonFree(blocked, window0814)).toBe(false)
    expect(personLabel(blocked, window0814)).toBe('Licence expired')
  })

  it('offers today and the next 13 Sri Lankan days', () => {
    // 20:00 UTC on 15 Dec is already 16 Dec in Colombo.
    const dates = scheduleDates(new Date('2026-12-15T20:00:00Z'))
    expect(dates).toHaveLength(14)
    expect(dates[0]).toEqual({ id: '2026-12-16', label: 'Today, 16 Dec 2026' })
    expect(dates[1]).toEqual({ id: '2026-12-17', label: 'Thu, 17 Dec 2026' })
  })
})
