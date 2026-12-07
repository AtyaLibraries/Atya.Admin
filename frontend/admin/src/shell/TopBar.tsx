import { useState } from "react";
import { Link, useNavigate } from "react-router";
import { LogOut, Menu, Moon, Rows3, Rows4, Sun } from "lucide-react";
import { useAuth } from "../auth/AuthContext";
import { IconButton } from "../ui/Button";
import { readPreferences, writePreferences, type Density, type Theme } from "./preferences";

export function TopBar({ onToggleNav, navOpen }: { onToggleNav: () => void; navOpen: boolean }) {
  const { session, logout } = useAuth();
  const navigate = useNavigate();
  const [prefs, setPrefs] = useState(readPreferences);
  const [signingOut, setSigningOut] = useState(false);

  const update = (next: { theme?: Theme; density?: Density }) => {
    const value = { ...prefs, ...next };
    setPrefs(value);
    writePreferences(value);
  };

  const signOut = async () => {
    setSigningOut(true);
    try {
      await logout();
      navigate("/login", { replace: true });
    } finally {
      setSigningOut(false);
    }
  };

  const user = session.status === "authenticated" ? session.user : null;

  return (
    <header className="ar-topbar">
      <div className="ar-topbar__start">
        <IconButton label={navOpen ? "Close navigation" : "Open navigation"} className="ar-topbar__menu" onClick={onToggleNav} aria-expanded={navOpen}>
          <Menu />
        </IconButton>
        <span className="ar-brand">
          <span className="ar-brand__mark" aria-hidden="true" />
          Atya <span className="ar-brand__accent">Admin</span>
        </span>
      </div>

      <div className="ar-topbar__end">
        <IconButton
          label={prefs.theme === "dark" ? "Switch to light theme" : "Switch to dark theme"}
          onClick={() => update({ theme: prefs.theme === "dark" ? "light" : "dark" })}
        >
          {prefs.theme === "dark" ? <Sun /> : <Moon />}
        </IconButton>
        <IconButton
          label={prefs.density === "comfortable" ? "Switch to compact density" : "Switch to comfortable density"}
          onClick={() => update({ density: prefs.density === "comfortable" ? "compact" : "comfortable" })}
        >
          {prefs.density === "comfortable" ? <Rows4 /> : <Rows3 />}
        </IconButton>

        {user && (
          <Link to="/account" className="ar-user" title="My account">
            <span className="ar-avatar" aria-hidden="true">
              {initials(user.displayName)}
            </span>
            <span className="ar-user__text">
              <span className="ar-user__name">{user.displayName}</span>
              <span className="ar-user__email">{user.email}</span>
              <span className="ar-visually-hidden">, My account</span>
            </span>
          </Link>
        )}

        <IconButton label="Sign out" onClick={signOut} disabled={signingOut}>
          <LogOut />
        </IconButton>
      </div>
    </header>
  );
}

function initials(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  const letters = parts.length > 1 ? `${parts[0]![0]}${parts[parts.length - 1]![0]}` : name.slice(0, 2);
  return letters.toUpperCase();
}
