import { useCallback, useEffect, useState } from "react";
import { api } from "../../api/client";
import type { AdminModuleInfo } from "../../manifest/ManifestContext";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { Table, type Column } from "../../ui/Table";

interface SystemInfo {
  platformVersion: string;
  runtime: string;
  operatingSystem: string;
  serverTimeUtc: string;
  /** null when the setting system.info.show-environment is off. */
  environment: string | null;
  modules: AdminModuleInfo[];
  warnings: ConfigurationWarning[];
}

interface ConfigurationWarning {
  code: string;
  message: string;
  action: string;
}

const moduleColumns: Column<AdminModuleInfo>[] = [
  { key: "name", header: "Module", render: (m) => m.displayName },
  { key: "id", header: "ID", render: (m) => <code>{m.id}</code> },
  { key: "version", header: "Version", render: (m) => <code>{m.version}</code>, numeric: true },
  { key: "deps", header: "Depends on", render: (m) => (m.dependencies.length ? m.dependencies.join(", ") : <span className="ar-muted">None</span>) },
];

export function SystemPage() {
  const [info, setInfo] = useState<SystemInfo | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(() => {
    setError(null);
    setInfo(null);
    api<SystemInfo>("/system/info")
      .then(setInfo)
      .catch((failure: unknown) => setError(failure instanceof Error ? failure.message : "Unknown error"));
  }, []);

  useEffect(load, [load]);

  return (
    <div className="ar-page">
      <header className="ar-page__header">
        <p className="ar-page__overline">Platform</p>
        <h1 className="ar-page__title">System</h1>
        <p className="ar-page__lead">Version, runtime and installed modules of this admin.</p>
      </header>

      {error && (
        <div className="ar-stack">
          <Alert tone="error" title="Could not load system information">
            {error}
          </Alert>
          <div>
            <Button onClick={load}>Try again</Button>
          </div>
        </div>
      )}

      {!info && !error && <Spinner label="Loading system information" />}

      {info && (
        <>
          <Panel title="Configuration warnings">
            {info.warnings.length === 0 ? (
              <p className="ar-muted">No configuration warnings.</p>
            ) : (
              <div className="ar-stack">
                {info.warnings.map((warning) => (
                  <Alert key={warning.code} tone="warning" title={warning.code}>
                    {warning.message} {warning.action}
                  </Alert>
                ))}
              </div>
            )}
          </Panel>

          <Panel title="Platform">
            <dl className="ar-facts">
              <div>
                <dt>Atya.Admin</dt>
                <dd>
                  <code>{info.platformVersion}</code>
                </dd>
              </div>
              <div>
                <dt>Runtime</dt>
                <dd>{info.runtime}</dd>
              </div>
              <div>
                <dt>Operating system</dt>
                <dd>{info.operatingSystem}</dd>
              </div>
              <div>
                <dt>Environment</dt>
                <dd>{info.environment === null ? <span className="ar-muted">Hidden</span> : info.environment}</dd>
              </div>
              <div>
                <dt>Server time (UTC)</dt>
                <dd>
                  <code>{new Date(info.serverTimeUtc).toISOString().replace("T", " ").slice(0, 19)}</code>
                </dd>
              </div>
            </dl>
          </Panel>

          <Panel title={`Installed modules · ${info.modules.length}`}>
            <Table columns={moduleColumns} rows={info.modules} rowKey={(m) => m.id} emptyText="No modules installed." />
          </Panel>
        </>
      )}
    </div>
  );
}
