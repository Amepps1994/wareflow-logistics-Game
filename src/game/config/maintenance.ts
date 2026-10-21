/**
 * Preventive forklift service (systems/maintenance.ts): what it costs, how long the forklift is off the floor, and
 * what it buys. Units: game minutes, game hours and dollars.
 *
 * Breakdowns come from the decision stream (systems/eventSystem.ts): about one decision every 25–45 game minutes, a
 * forklift breakdown about one in seven of them, each a forklift down for 15 game minutes or a $600 call-out. A
 * service takes a forklift off for 40 minutes; for the next two game days a fault that would have stopped it is
 * caught half the time, on a random stream of its own, so a game with no service plays exactly as before.
 */
export const SERVICE = {
  /** Game minutes off the floor. */
  minutes: 40,
  /** Now, whatever the hour; booked for tonight's quieter hours, cheaper (the technician's night rate, no rush). */
  feeNow: 400,
  feeNight: 250,
  /** Hour a night booking starts from (it waits for the forklift to be free). */
  nightHour: 22,
  /** Game hours a service covers, and the share of breakdowns it catches in that time. */
  coverHours: 48,
  catchShare: 0.5,
  /** Lines kept in the service log. */
  logSize: 12,
};
