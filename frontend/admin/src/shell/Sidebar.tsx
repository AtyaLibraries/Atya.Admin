import { NavLink } from "react-router";
import { House, type LucideIcon } from "lucide-react";

interface NavItem {
  to: string;
  label: string;
  icon: LucideIcon;
}

interface NavGroup {
  label: string;
  items: NavItem[];
}

// Step 1: static navigation. Step 2 builds this from the modules the server reports.
const groups: NavGroup[] = [{ label: "General", items: [{ to: "/", label: "Home", icon: House }] }];

export function Sidebar() {
  return (
    <nav className="ar-sidebar" aria-label="Main">
      {groups.map((group) => (
        <div key={group.label} className="ar-nav-group">
          <p className="ar-nav-group__label">{group.label}</p>
          <ul className="ar-nav-list">
            {group.items.map(({ to, label, icon: Icon }) => (
              <li key={to}>
                <NavLink to={to} end className="ar-nav-item">
                  <Icon className="ar-nav-item__icon" aria-hidden="true" />
                  <span>{label}</span>
                </NavLink>
              </li>
            ))}
          </ul>
        </div>
      ))}
    </nav>
  );
}
