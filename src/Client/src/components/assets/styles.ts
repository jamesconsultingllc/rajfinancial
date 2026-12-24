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

/** White text in dark mode where the shared muted color is gray; asset pages only. */
export const DARK_TEXT = "dark:[&_.text-muted-foreground]:text-foreground";

/** Darker than the shared destructive red in light mode, whose hover is below 4.5:1 with white. */
export const DESTRUCTIVE_BUTTON =
  "bg-red-700 text-white hover:bg-red-800 dark:bg-destructive dark:text-destructive-foreground dark:hover:bg-destructive/90 aria-disabled:opacity-50";

/** The shared menu and select highlight is gold; white text on it is too faint in light mode. */
export const MENU_ITEM = "focus:text-foreground dark:focus:text-accent-foreground";
