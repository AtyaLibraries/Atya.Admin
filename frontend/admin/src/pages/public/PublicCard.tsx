import type { ReactNode } from "react";
import { Link } from "react-router";
import { Panel } from "../../ui/Panel";
import "../../account/account.css";

/** Card for the pages a visitor opens from an email link: same look as the login page. */
export function PublicCard({ title, lead, children }: { title: string; lead?: string; children: ReactNode }) {
  return (
    <div className="ar-login">
      <Panel className="ar-login__card">
        <div className="ar-login__heading">
          <span className="ar-brand">
            <span className="ar-brand__mark" aria-hidden="true" />
            Atya <span className="ar-brand__accent">Admin</span>
          </span>
          <h1 className="ar-login__title">{title}</h1>
          {lead && <p className="ar-muted">{lead}</p>}
        </div>
        <div className="ar-login__form">{children}</div>
      </Panel>
    </div>
  );
}

export function BackToSignIn({ label = "Back to sign in" }: { label?: string }) {
  return (
    <Link to="/login" className="ar-button ar-button--ghost ar-button--block">
      {label}
    </Link>
  );
}

export const PASSWORD_HELP = "At least 12 characters, with at least 4 different characters.";
