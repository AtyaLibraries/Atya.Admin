import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from "react";
import { api } from "../api/client";
import { Alert } from "../ui/Alert";
import { Button } from "../ui/Button";
import { Spinner } from "../ui/Spinner";
import type { DeclaredPage } from "./pages";

export interface AdminModuleInfo {
  id: string;
  displayName: string;
  version: string;
  dependencies: string[];
}

export interface NavigationItem {
  id: string;
  label: string;
  route: string;
  icon?: string | null;
  group: string;
  order: number;
}

export interface PermissionDefinition {
  name: string;
  displayName: string;
  isDangerous: boolean;
}

/** What the server reports as installed. Source of truth for navigation and which module pages exist. */
export interface AdminManifest {
  platformVersion: string;
  modules: AdminModuleInfo[];
  navigation: NavigationItem[];
  /** Every declared permission (platform and modules). */
  permissions: PermissionDefinition[];
  /** Pages modules declared in C#, in declaration order; all of them, whatever the user may open. */
  pages: DeclaredPage[];
}

const ManifestContext = createContext<AdminManifest | null>(null);

/** Loads the manifest once the user is signed in; children render only when it is available. */
export function ManifestProvider({ children }: { children: ReactNode }) {
  const [manifest, setManifest] = useState<AdminManifest | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(() => {
    setError(null);
    api<AdminManifest>("/manifest")
      .then(setManifest)
      .catch((failure: unknown) => setError(failure instanceof Error ? failure.message : "Unknown error"));
  }, []);

  useEffect(load, [load]);

  if (error) {
    return (
      <div className="ar-fullscreen">
        <div className="ar-stack ar-narrow">
          <Alert tone="error" title="Could not load the admin configuration">
            {error}
          </Alert>
          <Button onClick={load}>Try again</Button>
        </div>
      </div>
    );
  }

  if (!manifest) {
    return (
      <div className="ar-fullscreen">
        <Spinner label="Loading modules" />
      </div>
    );
  }

  return <ManifestContext.Provider value={manifest}>{children}</ManifestContext.Provider>;
}

export function useManifest(): AdminManifest {
  const value = useContext(ManifestContext);
  if (!value) {
    throw new Error("useManifest must be used inside <ManifestProvider>");
  }
  return value;
}

export function useIsModuleInstalled(moduleId: string): boolean {
  return useManifest().modules.some((module) => module.id === moduleId);
}
