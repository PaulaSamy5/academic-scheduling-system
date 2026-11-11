import { CalendarCheck, CalendarClock, CalendarX } from 'lucide-react'
import { availabilityView, type AvailabilityFields } from '../api/availability'
import './availability.css'

/**
 * A person's teaching-day availability in one compact badge: "Provisional · Sun, Wed", "Confirmed · Tue" or "Not set".
 * The tooltip says what the status means (provisional = from the timetable, not confirmed).
 */
export default function AvailabilityBadge({ staff, compact = false }: { staff: AvailabilityFields; compact?: boolean }) {
  const v = availabilityView(staff)
  const Icon = v.tone === 'confirmed' ? CalendarCheck : v.tone === 'provisional' ? CalendarClock : CalendarX
  return (
    <span className={`avail-badge avail-${v.tone} ${compact ? 'avail-compact' : ''}`} title={v.description} aria-label={v.description}>
      <Icon size={compact ? 11 : 12} aria-hidden="true" />
      {!compact && <span className="avail-label">{v.label}</span>}
      {v.short && <span className="avail-days">{v.short}</span>}
      {compact && !v.short && <span className="avail-label">{v.needsSetup ? 'Days not set' : 'No restriction'}</span>}
    </span>
  )
}
