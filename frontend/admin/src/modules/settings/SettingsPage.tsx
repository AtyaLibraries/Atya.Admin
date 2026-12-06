import { useCallback, useEffect, useMemo, useState } from "react";
import { Search } from "lucide-react";
import { Alert } from "../../ui/Alert";
import { Button } from "../../ui/Button";
import { EmptyState, Panel } from "../../ui/Panel";
import { Spinner } from "../../ui/Spinner";
import { listSettings, type Setting } from "./api";
import { SettingHistoryDialog } from "./SettingHistoryDialog";
import { SettingRow } from "./SettingRow";
import "./settings.css";

interface ModuleSection {
  moduleId: string;
  moduleName: string;
  groups: { name: string; settings: Setting[] }[];
}

/** Groups the (already ordered) list by module, then group, keeping server order. */
function section(settings: Setting[]): ModuleSection[] {
  const modules: ModuleSection[] = [];
  for (const setting of settings) {
    let module = modules.find((m) => m.moduleId === setting.moduleId);
    if (!module) {
      module = { moduleId: setting.moduleId, moduleName: setting.moduleName, groups: [] };
      modules.push(module);
    }
    let group = module.groups.find((g) => g.name === setting.group);
    if (!group) {
      group = { name: setting.group, settings: [] };
      module.groups.push(group);
    }
    group.settings.push(setting);
  }
  return modules;
}

export function SettingsPage() {
  const [settings, setSettings] = useState<Setting[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [search, setSearch] = useState("");
  const [history, setHistory] = useState<Setting | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setSettings(await listSettings());
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : "Unknown error");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const sections = useMemo(() => {
    const term = search.trim().toLowerCase();
    const shown = term ? settings.filter((s) => s.displayName.toLowerCase().includes(term) || s.key.toLowerCase().includes(term)) : settings;
    return section(shown);
  }, [settings, search]);

  function replace(updated: Setting) {
    setSettings((current) => current.map((s) => (s.key === updated.key ? updated : s)));
  }

  return (
    <div className="ar-page">
      <header className="ar-page__header">
        <p className="ar-page__overline">Platform</p>
        <h1 className="ar-page__title">Settings</h1>
        <p className="ar-page__lead">Options that modules declare. Changes apply immediately and are recorded in each setting's history.</p>
      </header>

      <div className="ar-search" role="search">
        <Search className="ar-search__icon" aria-hidden="true" />
        <input type="search" className="ar-input ar-search__input" aria-label="Search settings" placeholder="Search by name or key…" value={search} onChange={(event) => setSearch(event.target.value)} />
      </div>

      {error && (
        <div className="ar-stack">
          <Alert tone="error" title="Could not load settings">
            {error}
          </Alert>
          <div>
            <Button onClick={() => void load()}>Try again</Button>
          </div>
        </div>
      )}

      {loading && settings.length === 0 && !error && <Spinner label="Loading settings" />}

      {!loading && !error && sections.length === 0 && (
        <Panel>
          <EmptyState icon={<Search />} title={search.trim() ? "No settings match your search" : "No settings declared"}>
            {search.trim() ? "Try a different name or key." : "Modules that declare settings will appear here."}
          </EmptyState>
        </Panel>
      )}

      {sections.map((module) => (
        <Panel key={module.moduleId} title={module.moduleName}>
          {module.groups.map((group) => (
            <div key={group.name} className="ar-settings__group">
              <h3 className="ar-settings__group-title">{group.name}</h3>
              {group.settings.map((setting) => (
                <SettingRow key={setting.key} setting={setting} onChanged={replace} onReload={() => void load()} onHistory={setHistory} />
              ))}
            </div>
          ))}
        </Panel>
      ))}

      {history && <SettingHistoryDialog setting={history} onClose={() => setHistory(null)} />}
    </div>
  );
}
