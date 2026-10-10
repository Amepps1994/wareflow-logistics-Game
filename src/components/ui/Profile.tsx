import { useId, useState, type FormEvent } from 'react';
import { BADGES, BADGE_COLORS, DEFAULT_TITLE, PROFILE_LIMITS, initials, profileProblem, type BadgeColor, type PlayerProfile } from '../../game/save/profile';
import { useProfileStore } from '../../stores/profileStore';
import { Button, cx } from './primitives';
import { IconCheck, IconTriangleAlert, IconUserRound } from './icons';
import s from './Profile.module.css';

const BADGE_LABEL: Record<BadgeColor, string> = { amber: 'Amber', blue: 'Blue', teal: 'Teal', green: 'Green', violet: 'Violet', rose: 'Rose', slate: 'Slate' };

/** The player's initials on their badge colour; a person outline when there is no profile. */
export function Avatar({ profile, size = 34, className }: { profile: Pick<PlayerProfile, 'name' | 'badge'> | null; size?: number; className?: string }) {
  const text = profile ? initials(profile.name) : '';
  const [light, dark] = BADGE_COLORS[profile?.badge ?? 'amber'];
  return (
    <span
      className={cx(s.avatar, !text && s.avatarEmpty, className)}
      style={{ width: size, height: size, fontSize: Math.round(size * 0.37), background: text ? `linear-gradient(150deg, ${light}, ${dark})` : undefined }}
      aria-hidden
    >
      {text || <IconUserRound size={Math.round(size * 0.5)} />}
    </span>
  );
}

/**
 * Make or change the profile: name, job title and badge colour, with a live
 * preview of the badge. Saving writes it to this computer.
 */
export function ProfileEditor({
  heading,
  intro,
  submitLabel,
  cancelLabel,
  onDone,
  onCancel,
}: {
  heading: string;
  intro?: string;
  submitLabel: string;
  cancelLabel: string;
  onDone: () => void;
  onCancel: () => void;
}) {
  const current = useProfileStore((p) => p.profile);
  const save = useProfileStore((p) => p.save);
  const [name, setName] = useState(current?.name ?? '');
  const [title, setTitle] = useState(current?.title ?? '');
  const [badge, setBadge] = useState<BadgeColor>(current?.badge ?? 'amber');
  const [error, setError] = useState('');
  const badgeLabel = useId();

  const submit = (e: FormEvent) => {
    e.preventDefault();
    const problem = profileProblem({ name });
    if (problem || !save({ name, title, badge })) {
      setError(problem ?? 'Enter your name.');
      return;
    }
    onDone();
  };

  return (
    <form className={s.editor} onSubmit={submit} aria-label={heading} noValidate>
      <div className={s.preview}>
        <Avatar profile={{ name, badge }} size={46} />
        <span className={s.previewText}>
          <strong className={s.heading}>{heading}</strong>
          <span>
            {name.trim() || 'Your name'} · {title.trim() || DEFAULT_TITLE}
          </span>
        </span>
      </div>
      {intro ? <p className={s.intro}>{intro}</p> : null}
      <label className={s.label}>
        <span>Your name</span>
        <input
          className={cx(s.input, error && s.inputBad)}
          value={name}
          maxLength={PROFILE_LIMITS.name}
          autoComplete="name"
          spellCheck={false}
          placeholder="e.g. Sam Rivera"
          aria-invalid={!!error}
          onChange={(e) => {
            setName(e.currentTarget.value);
            setError('');
          }}
          autoFocus
          data-profile-name
        />
      </label>
      <label className={s.label}>
        <span>Job title</span>
        <input className={s.input} value={title} maxLength={PROFILE_LIMITS.title} placeholder={DEFAULT_TITLE} onChange={(e) => setTitle(e.currentTarget.value)} />
      </label>
      <div className={s.label}>
        <span id={badgeLabel}>Badge colour</span>
        <div className={s.swatches} role="radiogroup" aria-labelledby={badgeLabel}>
          {BADGES.map((b) => (
            <button
              key={b}
              type="button"
              role="radio"
              aria-checked={badge === b}
              aria-label={BADGE_LABEL[b]}
              title={BADGE_LABEL[b]}
              className={cx(s.swatch, badge === b && s.swatchOn)}
              style={{ background: `linear-gradient(150deg, ${BADGE_COLORS[b][0]}, ${BADGE_COLORS[b][1]})` }}
              onClick={() => setBadge(b)}
            >
              {badge === b ? <IconCheck size={14} strokeWidth={3} /> : null}
            </button>
          ))}
        </div>
      </div>
      {error ? (
        <p className={s.error} role="alert">
          <IconTriangleAlert size={14} /> {error}
        </p>
      ) : null}
      <div className={s.actions}>
        <Button size="sm" variant="ghost" onClick={onCancel}>
          {cancelLabel}
        </Button>
        <Button size="sm" variant="primary" type="submit" data-profile-save>
          {submitLabel}
        </Button>
      </div>
    </form>
  );
}
