import { useId, type ReactNode } from "react";

/** Arcline panel: hairline border with the bracketed-corner signature. */
export function Panel({ title, actions, children, className }: { title?: string; actions?: ReactNode; children: ReactNode; className?: string }) {
  const titleId = useId();
  return (
    // A titled panel is a named region, so screen reader users can jump to it.
    <section className={`ar-panel ${className ?? ""}`.trim()} aria-labelledby={title ? titleId : undefined}>
      {(title || actions) && (
        <header className="ar-panel__header">
          {title && <h2 id={titleId} className="ar-panel__title">{title}</h2>}
          {actions}
        </header>
      )}
      <div className="ar-panel__body">{children}</div>
    </section>
  );
}

/** Empty state: icon, message and an optional next action. */
export function EmptyState({ icon, title, children, action }: { icon: ReactNode; title: string; children?: ReactNode; action?: ReactNode }) {
  return (
    <div className="ar-empty">
      <div className="ar-empty__icon" aria-hidden="true">
        {icon}
      </div>
      <p className="ar-empty__title">{title}</p>
      {children && <p className="ar-muted">{children}</p>}
      {action}
    </div>
  );
}
