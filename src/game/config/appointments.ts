/**
 * The Dock schedule's rules (systems/appointments.ts): how far ahead and how far a booked arrival can move, how many
 * changes the site office makes in a day for nothing, and what a carrier charges for the rest. Units: game minutes and
 * dollars.
 *
 * A booking is the carrier's slot, agreed when the client's truck is booked (20–38 game minutes ahead of its arrival:
 * scheduleSystem). The site can ask for another slot before the driver sets off, a quarter of an hour at a time, but
 * the shipment's deadline is the client's and never moves: a truck moved later has that much less time to be handled.
 */
export const APPOINTMENTS = {
  /** No change once the truck is this close to setting off on the public road: the driver is on the way. */
  noticeMinutes: 5,
  /** The steps a booking moves by: a quarter of an hour, the gate's slot. */
  step: 15,
  /** Furthest from its first booked arrival, later and earlier (a carrier can rarely come much sooner than booked). */
  maxLater: 45,
  maxEarlier: 15,
  /**
   * Game minutes a moved booking must leave between its new arrival and the latest it can be done by (the delivery's
   * deadline, an order's leave-by) on top of its own door time: check-in, the drive to a door and some slack.
   */
  keepMargin: 15,
  /** Changes a day the site office makes for nothing (the carriers take a few as routine), and more per logistics coordinator. */
  freePerDay: 2,
  perCoordinator: 2,
  /**
   * What a carrier charges to rebook beyond those: about a quarter of an hour of the detention it would charge for
   * waiting in the yard past its free hour ($4 a game minute), so a rebooking pays only when it saves a real wait.
   */
  fee: 60,
  /** The Dock schedule's view ahead (booked trucks come at most 38 game minutes ahead; the bands run on from there). */
  bandHours: 12,
};

/**
 * Off-peak deliveries (systems/offPeak.ts): what a client takes off its pay a pallet for keeping its deliveries out of the
 * rush hours, and when a delivery arrives after its booking (scheduleSystem: 20–34 game minutes).
 */
export const OFF_PEAK = {
  discount: 0.05,
  arriveAfter: 20,
  arriveWithin: 34,
};
