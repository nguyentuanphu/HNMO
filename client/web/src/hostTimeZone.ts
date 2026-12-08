const DEFAULT_HOST_TIME_ZONE = 'Australia/Sydney';

let hostTimeZone = DEFAULT_HOST_TIME_ZONE;

/** Gets the effective host IANA/Windows time zone (defaults to Australia/Sydney). */
export function getHostTimeZone(): string {
  return hostTimeZone;
}

/** Updates the cached host time zone when a valid zone identifier is provided. */
export function setHostTimeZone(timeZoneId: string | null | undefined): string {
  if (typeof timeZoneId !== 'string') return hostTimeZone;
  const trimmed = timeZoneId.trim();
  if (!trimmed) return hostTimeZone;
  try {
    new Intl.DateTimeFormat('en-US', { timeZone: trimmed });
    hostTimeZone = trimmed;
  } catch {
    // Ignore invalid zone names and keep the existing host zone.
  }
  return hostTimeZone;
}
