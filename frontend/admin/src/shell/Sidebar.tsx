import { NavLink } from "react-router";
import { useManifest, type NavigationItem } from "../manifest/ManifestContext";
import { iconFor } from "./icons";

// Home belongs to the shell itself, not to a module.
const home: NavigationItem = { id: "shell.home", label: "Home", route: "/", icon: "house", group: "General", order: -1000 };

/** Sidebar built from the navigation items the server reports (already sorted by group, order, label). */
export function Sidebar() {
  const { navigation } = useManifest();

  const groups = new Map<string, NavigationItem[]>();
  for (const item of [home, ...navigation]) {
    const list = groups.get(item.group) ?? [];
    list.push(item);
    groups.set(item.group, list);
  }

  return (
    <nav className="ar-sidebar" aria-label="Main">
      {[...groups].map(([group, items]) => (
        <div key={group} className="ar-nav-group">
          <p className="ar-nav-group__label">{group}</p>
          <ul className="ar-nav-list">
            {items.map((item) => {
              const Icon = iconFor(item.icon);
              return (
                <li key={item.id}>
                  <NavLink to={item.route} end={item.route === "/"} className="ar-nav-item">
                    <Icon className="ar-nav-item__icon" aria-hidden="true" />
                    <span>{item.label}</span>
                  </NavLink>
                </li>
              );
            })}
          </ul>
        </div>
      ))}
    </nav>
  );
}
