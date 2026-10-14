import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { useSim, rowsEqual } from '../../../hooks/useSim';
import { fmtMoney } from '../../../utils/format';
import s from './DaysChart.module.css';

const FALLBACK_W = 320; // the chart's width until its panel has been measured
const H = 116;
const TOP = 8;
const BOTTOM = 18; // room for the day labels
const LEFT = 34; // room for the axis labels
const MAX_BAR = 16;
const R = 4;
const TIP_ROOM = 70; // the tooltip's height (three lines) and its gap

/** True when the scrolling panel would cut the tooltip off above the chart. */
function cutOffAbove(el: HTMLElement): boolean {
  let sc = el.parentElement;
  while (sc && !/auto|scroll/.test(getComputedStyle(sc).overflowY)) sc = sc.parentElement;
  return el.getBoundingClientRect().top - (sc ? sc.getBoundingClientRect().top : 0) < TIP_ROOM;
}

/** A bar from the baseline to y, rounded only at its data end (top when positive, bottom when negative). */
function barPath(x: number, w: number, base: number, y: number): string {
  const h = Math.abs(base - y);
  const r = Math.min(R, w / 2, h);
  if (y <= base) return `M${x},${base} V${y + r} Q${x},${y} ${x + r},${y} H${x + w - r} Q${x + w},${y} ${x + w},${y + r} V${base} Z`;
  return `M${x},${base} V${y - r} Q${x},${y} ${x + r},${y} H${x + w - r} Q${x + w},${y} ${x + w},${y - r} V${base} Z`;
}

/** A clean axis value at or above v: 1, 2, 2.5 or 5 times a power of ten. */
function niceCeil(v: number): number {
  if (v <= 0) return 0;
  const p = 10 ** Math.floor(Math.log10(v));
  for (const m of [1, 2, 2.5, 5, 10]) if (m * p >= v) return m * p;
  return 10 * p;
}

/** An axis value in round thousands: $20k, −$2.5k. */
function axisLabel(v: number): string {
  if (v === 0) return '0';
  const a = Math.abs(v);
  const text = a >= 1000 ? `$${(a / 1000).toLocaleString('en-US', { maximumFractionDigits: 1 })}k` : `$${a}`;
  return v < 0 ? `−${text}` : text;
}

/**
 * The site's net result for each of the last 14 days, profit above the line
 * and loss below it, with the day's figures on hover. The table under it in
 * the Performance tab carries the same numbers.
 */
export function DaysChart() {
  const days = useSim(
    (st) =>
      st.economy.days.slice(-14).map((d) => ({
        day: d.day,
        net: Math.round(d.revenue - d.costs - d.penalties),
        shipments: d.shipments,
        late: d.late,
      })),
    rowsEqual,
  );
  const [hover, setHover] = useState<number | null>(null);
  const [below, setBelow] = useState(false);
  // the viewBox is as wide as the panel, so one SVG unit is one CSS px and the tick text keeps its token size
  const [W, setW] = useState(FALLBACK_W);
  const [left, setLeft] = useState(LEFT);
  const wrap = useRef<HTMLDivElement>(null);
  const drawn = days.length >= 2;
  useLayoutEffect(() => {
    const el = wrap.current;
    if (!el || !drawn) return;
    const measure = () => {
      const w = Math.round(el.getBoundingClientRect().width);
      if (w) setW(w);
      // the axis labels grow with the UI size, so the gutter they sit in follows
      const scale = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--ui-scale')) || 1;
      setLeft(Math.ceil(LEFT * scale));
    };
    measure();
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    return () => ro.disconnect();
  }, [drawn]);
  // touch has no hover: a tap leaves the figures up, and a tap anywhere else puts them away
  useEffect(() => {
    if (hover === null) return;
    const away = (e: PointerEvent) => {
      if (!wrap.current?.contains(e.target as Node)) setHover(null);
    };
    // the panel can scroll under a still pointer: choose above or below again
    const place = () => wrap.current && setBelow(cutOffAbove(wrap.current));
    document.addEventListener('pointerdown', away);
    document.addEventListener('scroll', place, true);
    return () => {
      document.removeEventListener('pointerdown', away);
      document.removeEventListener('scroll', place, true);
    };
  }, [hover]);
  if (days.length < 2) return null;

  // the tooltip sits above the chart unless the scrolling panel would cut it off there
  const show = (i: number) => {
    if (wrap.current) setBelow(cutOffAbove(wrap.current));
    setHover(i);
  };

  const hi = niceCeil(Math.max(0, ...days.map((d) => d.net)));
  const lo = -niceCeil(Math.max(0, ...days.map((d) => -d.net)));
  const span = hi - lo || 1;
  const plotH = H - TOP - BOTTOM;
  const y = (v: number) => TOP + ((hi - v) / span) * plotH;
  const base = y(0);
  const slot = (W - left) / days.length;
  const bw = Math.min(MAX_BAR, slot - 2);
  // the zero line always (also when every day is a loss); the top and bottom values only where their labels clear it
  const ticks = [0, ...[hi, lo].filter((v) => v !== 0 && Math.abs(y(v) - base) >= 12)];
  const h = hover === null ? null : days[hover]!;
  const best = days.reduce((a, d) => (d.net > a.net ? d : a), days[0]!);

  return (
    <div ref={wrap} className={s.wrap} onPointerLeave={(e) => e.pointerType !== 'touch' && setHover(null)} onPointerCancel={() => setHover(null)}>
      <svg viewBox={`0 0 ${W} ${H}`} className={s.svg} role="img" aria-label={`Net result per day, days ${days[0]!.day} to ${days.at(-1)!.day}; best day ${best.day} at ${fmtMoney(best.net, { sign: true })}`}>
        {ticks.map((v) => (
          <g key={v}>
            <line x1={left} x2={W} y1={y(v)} y2={y(v)} className={v === 0 ? s.zero : s.grid} />
            <text x={left - 6} y={y(v) + 3.5} className={s.tick} textAnchor="end">
              {axisLabel(v)}
            </text>
          </g>
        ))}
        {days.map((d, i) => {
          const x = left + i * slot + (slot - bw) / 2;
          return (
            <g key={d.day}>
              {d.net !== 0 ? <path d={barPath(x, bw, base, y(d.net))} className={d.net > 0 ? s.profit : s.loss} opacity={hover === null || hover === i ? 1 : 0.45} /> : null}
              {i === 0 || i === days.length - 1 ? (
                <text x={x + bw / 2} y={H - 4} className={s.tick} textAnchor="middle">
                  Day {d.day}
                </text>
              ) : null}
              {/* the whole column answers the pointer, not just the bar */}
              <rect x={left + i * slot} y={0} width={slot} height={H - BOTTOM} className={s.hit}
                onPointerEnter={(e) => e.pointerType !== 'touch' && show(i)}
                onPointerDown={(e) => (e.pointerType === 'touch' && hover === i ? setHover(null) : show(i))}
              />
            </g>
          );
        })}
      </svg>
      {h ? (
        <div className={below ? `${s.tip} ${s.tipBelow}` : s.tip} style={{ left: `${Math.min(80, Math.max(20, ((left + (hover! + 0.5) * slot) / W) * 100))}%` }} role="status">
          <strong>Day {h.day}</strong>
          <span>{fmtMoney(h.net, { sign: true })} net</span>
          <span>
            {h.shipments} shipped{h.late ? `, ${h.late} late` : ''}
          </span>
        </div>
      ) : null}
    </div>
  );
}
