// Per-browser display preferences (theme, density). Stored locally; never sent to the server.

export type Theme = "dark" | "light";
export type Density = "comfortable" | "compact";

interface Preferences {
  theme: Theme;
  density: Density;
}

const KEY = "atya-admin:preferences";

function systemTheme(): Theme {
  return window.matchMedia?.("(prefers-color-scheme: light)").matches ? "light" : "dark";
}

export function readPreferences(): Preferences {
  let stored: Partial<Preferences> = {};
  try {
    stored = JSON.parse(localStorage.getItem(KEY) ?? "{}") as Partial<Preferences>;
  } catch {
    // Storage blocked or corrupt: fall back to defaults.
  }
  return {
    theme: stored.theme === "light" || stored.theme === "dark" ? stored.theme : systemTheme(),
    density: stored.density === "compact" ? "compact" : "comfortable",
  };
}

export function writePreferences(preferences: Preferences): void {
  apply(preferences);
  try {
    localStorage.setItem(KEY, JSON.stringify(preferences));
  } catch {
    // Not persisted; the choice still applies to this page.
  }
}

export function applyStoredPreferences(): void {
  apply(readPreferences());
}

function apply({ theme, density }: Preferences): void {
  const root = document.documentElement;
  root.dataset.theme = theme;
  root.dataset.density = density;
}
