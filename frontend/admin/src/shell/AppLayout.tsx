import { useEffect, useState } from "react";
import { Outlet, useLocation } from "react-router";
import { Sidebar } from "./Sidebar";
import { TopBar } from "./TopBar";

/** The signed-in frame: top bar, sidebar (a drawer on small screens) and the page. */
export function AppLayout() {
  const [navOpen, setNavOpen] = useState(false);
  const location = useLocation();

  // Close the mobile drawer after navigating.
  useEffect(() => setNavOpen(false), [location.pathname]);

  return (
    <div className="ar-app" data-nav-open={navOpen || undefined}>
      <TopBar onToggleNav={() => setNavOpen((open) => !open)} navOpen={navOpen} />
      <Sidebar />
      {navOpen && <div className="ar-app__scrim" onClick={() => setNavOpen(false)} aria-hidden="true" />}
      {/* The scroll container: focusable, so a page with no controls of its own can still be scrolled from the keyboard. */}
      <main className="ar-app__main" id="main" tabIndex={0}>
        <Outlet />
      </main>
    </div>
  );
}
