/** Small, reusable HUD building blocks. */
import { useEffect, useRef, useState, type ReactNode, type ButtonHTMLAttributes } from 'react';
import type { Tone } from '../../game/ui-model/describe';
import { reducedMotion } from '../../hooks/useDocumentSettings';
import {
  IconCircleAlert,
  IconCircleCheck,
  IconCircleDot,
  IconInfo,
  IconTriangleAlert,
  type IconComponent,
} from './icons';
import s from './primitives.module.css';

export function cx(...parts: (string | false | null | undefined)[]): string {
  return parts.filter(Boolean).join(' ');
}

// ---------------------------------------------------------------------------
// Buttons
// ---------------------------------------------------------------------------

export interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: 'primary' | 'secondary' | 'ghost' | 'danger' | 'success';
  size?: 'sm' | 'md';
  icon?: IconComponent;
  iconRight?: IconComponent;
  block?: boolean;
}

export function Button({ variant = 'secondary', size = 'md', icon: Icon, iconRight: IconR, block, className, children, type = 'button', ...rest }: ButtonProps) {
  return (
    <button type={type} className={cx(s.btn, s[`btn-${variant}`], s[`btn-${size}`], block && s.block, className)} {...rest}>
      {Icon ? <Icon size={size === 'sm' ? 14 : 16} /> : null}
      {children ? <span>{children}</span> : null}
      {IconR ? <IconR size={size === 'sm' ? 14 : 16} /> : null}
    </button>
  );
}

export interface IconButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  icon: IconComponent;
  label: string;
  active?: boolean;
  size?: 'sm' | 'md' | 'lg';
  badge?: number;
}

export function IconButton({ icon: Icon, label, active, size = 'md', badge, className, type = 'button', ...rest }: IconButtonProps) {
  return (
    <button type={type} aria-label={label} title={label} className={cx(s.iconBtn, s[`icon-${size}`], active && s.iconActive, className)} {...rest}>
      <Icon size={size === 'sm' ? 15 : size === 'lg' ? 19 : 17} />
      {badge ? <span className={s.badge}>{badge > 99 ? '99+' : badge}</span> : null}
    </button>
  );
}

// ---------------------------------------------------------------------------
// Status chips & progress
// ---------------------------------------------------------------------------

const TONE_ICON: Record<Tone, IconComponent> = {
  good: IconCircleCheck,
  info: IconCircleDot,
  warn: IconTriangleAlert,
  bad: IconCircleAlert,
  neutral: IconCircleDot,
  accent: IconInfo,
};

export function Chip({ tone = 'neutral', children, icon, iconless, className }: { tone?: Tone; children: ReactNode; icon?: IconComponent; iconless?: boolean; className?: string }) {
  const Icon = icon ?? TONE_ICON[tone];
  return (
    <span className={cx(s.chip, s[`tone-${tone}`], className)}>
      {iconless ? null : <Icon size={12} strokeWidth={2.4} />}
      {children}
    </span>
  );
}

export function Dot({ tone = 'neutral' }: { tone?: Tone }) {
  return <span className={cx(s.dot, s[`dot-${tone}`])} aria-hidden />;
}

export function Progress({ value, tone = 'good', size = 'md', label }: { value: number; tone?: Tone; size?: 'sm' | 'md'; label?: string }) {
  const pct = Math.round(Math.max(0, Math.min(1, value)) * 100);
  return (
    <span className={cx(s.progress, s[`progress-${size}`])} role="progressbar" aria-valuenow={pct} aria-valuemin={0} aria-valuemax={100} aria-label={label}>
      <span className={cx(s.progressFill, s[`fill-${pct >= 100 ? 'good' : tone}`])} style={{ width: `${pct}%` }} />
    </span>
  );
}

// ---------------------------------------------------------------------------
// Layout helpers
// ---------------------------------------------------------------------------

/** A label and its value on one line; a value too long for it ends in an ellipsis, or with `wrap` (a sentence) wraps. */
export function KV({ label, children, tone, wrap }: { label: ReactNode; children: ReactNode; tone?: Tone; wrap?: boolean }) {
  return (
    <div className={s.kv}>
      <span className={s.kvLabel}>{label}</span>
      <span className={cx(s.kvValue, wrap && s.kvWrap, tone && s[`text-${tone}`])}>{children}</span>
    </div>
  );
}

export function Section({ title, aside, children, className }: { title: ReactNode; aside?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <section className={cx(s.section, className)}>
      <header className={s.sectionHead}>
        <h3>{title}</h3>
        {aside ? <span className={s.sectionAside}>{aside}</span> : null}
      </header>
      {children}
    </section>
  );
}

export interface SegmentOption<T extends string> {
  value: T;
  label: ReactNode;
  title?: string;
  icon?: IconComponent;
}

export function Segmented<T extends string>({
  value,
  options,
  onChange,
  label,
  size = 'md',
}: {
  value: T;
  options: SegmentOption<T>[];
  onChange: (v: T) => void;
  label: string;
  size?: 'sm' | 'md';
}) {
  return (
    <div className={cx(s.segmented, s[`seg-${size}`])} role="radiogroup" aria-label={label}>
      {options.map((o) => {
        const Icon = o.icon;
        return (
          <button
            key={o.value}
            type="button"
            role="radio"
            aria-checked={o.value === value}
            title={o.title}
            className={cx(s.segment, o.value === value && s.segmentOn)}
            onClick={() => onChange(o.value)}
          >
            {Icon ? <Icon size={14} /> : null}
            {o.label}
          </button>
        );
      })}
    </div>
  );
}

export function Kbd({ children }: { children: ReactNode }) {
  return <kbd className={s.kbd}>{children}</kbd>;
}

/** Accessible on/off switch. */
export function Toggle({ checked, onChange, label, disabled }: { checked: boolean; onChange: (v: boolean) => void; label: string; disabled?: boolean }) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-label={label}
      title={label}
      disabled={disabled}
      className={cx(s.toggle, checked && s.toggleOn)}
      onClick={() => onChange(!checked)}
    >
      <span className={s.toggleKnob} />
    </button>
  );
}

/** Settings row: label + description on the left, control on the right. */
export function Field({ label, hint, children }: { label: ReactNode; hint?: ReactNode; children: ReactNode }) {
  return (
    <div className={s.field}>
      <span className={s.fieldLabel}>{label}</span>
      <div className={s.fieldControl}>{children}</div>
      {hint ? <span className={s.fieldHint}>{hint}</span> : null}
    </div>
  );
}

/** Number that eases towards its new value and briefly flashes up/down. */
export function AnimatedNumber({ value, format, className, flash = true }: { value: number; format: (n: number) => string; className?: string; flash?: boolean }) {
  const [shown, setShown] = useState(value);
  const [dir, setDir] = useState<0 | 1 | -1>(0);
  const from = useRef(value);
  const raf = useRef(0);
  const cur = useRef(value);
  useEffect(() => {
    if (value === cur.current) return;
    cancelAnimationFrame(raf.current);
    from.current = cur.current;
    if (flash) setDir(value > cur.current ? 1 : -1);
    const timer = window.setTimeout(() => setDir(0), 900);
    if (reducedMotion()) {
      // no count-up: the new value shows at once (the colour still says which way it went)
      cur.current = value;
      setShown(value);
      return () => window.clearTimeout(timer);
    }
    const start = performance.now();
    const dur = 650;
    const step = (t: number) => {
      const k = Math.min(1, (t - start) / dur);
      const e = 1 - Math.pow(1 - k, 3);
      const v = from.current + (value - from.current) * e;
      cur.current = k >= 1 ? value : v;
      setShown(cur.current);
      if (k < 1) raf.current = requestAnimationFrame(step);
    };
    raf.current = requestAnimationFrame(step);
    return () => {
      cancelAnimationFrame(raf.current);
      window.clearTimeout(timer);
    };
  }, [value, flash]);
  return <span className={cx(s.num, dir === 1 && s.numUp, dir === -1 && s.numDown, className)}>{format(shown)}</span>;
}

export function Sparkline({ values, tone = 'info', height = 28, width = 120, fill = true }: { values: number[]; tone?: Tone; height?: number; width?: number; fill?: boolean }) {
  if (values.length < 2) return <svg width={width} height={height} className={s.spark} aria-hidden />;
  const min = Math.min(...values);
  const max = Math.max(...values);
  const span = max - min || 1;
  const pts = values.map((v, i) => [(i / (values.length - 1)) * width, height - 3 - ((v - min) / span) * (height - 6)] as const);
  const d = pts.map(([x, y], i) => `${i ? 'L' : 'M'}${x.toFixed(1)},${y.toFixed(1)}`).join(' ');
  return (
    <svg width={width} height={height} viewBox={`0 0 ${width} ${height}`} className={cx(s.spark, s[`spark-${tone}`])} aria-hidden>
      {fill ? <path d={`${d} L${width},${height} L0,${height} Z`} className={s.sparkFill} /> : null}
      <path d={d} className={s.sparkLine} />
      <circle cx={pts[pts.length - 1]![0]} cy={pts[pts.length - 1]![1]} r={2.4} className={s.sparkDot} />
    </svg>
  );
}

export function Empty({ icon: Icon, title, children }: { icon: IconComponent; title: string; children?: ReactNode }) {
  return (
    <div className={s.empty}>
      <Icon size={22} />
      <strong>{title}</strong>
      {children ? <p>{children}</p> : null}
    </div>
  );
}

/** Small square icon tile used in panel headers and lists. */
export function IconTile({ icon: Icon, tone = 'info', size = 'md' }: { icon: IconComponent; tone?: Tone; size?: 'sm' | 'md' | 'lg' }) {
  return (
    <span className={cx(s.tile, s[`tile-${tone}`], s[`tile-${size}`])} aria-hidden>
      <Icon size={size === 'lg' ? 22 : size === 'sm' ? 14 : 18} />
    </span>
  );
}
