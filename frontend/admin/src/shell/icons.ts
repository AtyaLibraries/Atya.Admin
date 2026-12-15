import {
  Blocks,
  ChartColumn,
  FileText,
  House,
  KeyRound,
  LayoutDashboard,
  Mail,
  Package,
  ScrollText,
  Server,
  Settings,
  Shield,
  ShieldAlert,
  ShoppingCart,
  Ticket,
  Users,
  type LucideIcon,
} from "lucide-react";

/**
 * Lucide icons modules may name in their navigation items (kebab-case names).
 * Kept small on purpose so the bundle only carries icons we use; unknown names fall back to "blocks".
 */
const icons: Record<string, LucideIcon> = {
  blocks: Blocks,
  "chart-column": ChartColumn,
  "file-text": FileText,
  house: House,
  "key-round": KeyRound,
  "layout-dashboard": LayoutDashboard,
  mail: Mail,
  package: Package,
  "scroll-text": ScrollText,
  server: Server,
  settings: Settings,
  shield: Shield,
  "shield-alert": ShieldAlert,
  "shopping-cart": ShoppingCart,
  ticket: Ticket,
  users: Users,
};

export function iconFor(name: string | null | undefined): LucideIcon {
  return (name && icons[name]) || Blocks;
}
