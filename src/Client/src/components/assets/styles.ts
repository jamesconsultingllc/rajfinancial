/**
 * Classes shared by the asset pages. `--ring` (gold) is about 2.7:1 on the light
 * background, so light mode uses `gold-dark` for focus.
 */
export const FOCUS =
  "focus-visible:ring-gold-dark dark:focus-visible:ring-ring focus:ring-gold-dark dark:focus:ring-ring";

export const RING = `focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-offset-2 focus-visible:ring-offset-background ${FOCUS}`;

export const CONTROL = `bg-background border-muted-foreground/80 text-base md:text-sm text-foreground ${FOCUS}`;

export const LINK = `rounded-sm underline-offset-4 hover:underline ${RING}`;

export const OUTLINE_BUTTON = `border-muted-foreground/80 hover:text-foreground ${FOCUS}`;

/** Dark text on gold in both themes; the shared button style is unchanged. */
export const PRIMARY_BUTTON = `text-foreground dark:text-primary-foreground ${FOCUS}`;
