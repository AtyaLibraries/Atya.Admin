import type { ReactNode } from "react";
import { CircleAlert, CircleCheck, Info, TriangleAlert } from "lucide-react";

type Tone = "info" | "success" | "warning" | "error";

const icons = { info: Info, success: CircleCheck, warning: TriangleAlert, error: CircleAlert } as const;

/** Arcline alert.inline. Status is shown by icon and text, never by colour alone. */
export function Alert({ tone = "info", title, children }: { tone?: Tone; title?: string; children?: ReactNode }) {
  const Icon = icons[tone];
  return (
    <div className={`ar-alert ar-alert--${tone}`} role={tone === "error" ? "alert" : "status"}>
      <Icon className="ar-alert__icon" aria-hidden="true" />
      <div className="ar-alert__body">
        {title && <p className="ar-alert__title">{title}</p>}
        {children && <div>{children}</div>}
      </div>
    </div>
  );
}
