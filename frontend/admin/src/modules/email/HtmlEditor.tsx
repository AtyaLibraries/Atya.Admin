import { forwardRef, useEffect, useImperativeHandle, useRef } from "react";
import { basicSetup, EditorView } from "codemirror";
import { html } from "@codemirror/lang-html";
import shadowCss from "./editor-shadow.css?inline";

export interface HtmlEditorHandle {
  insertAtCursor(text: string): void;
  focus(): void;
}

interface HtmlEditorProps {
  value: string;
  label: string;
  readOnly: boolean;
  onChange(value: string): void;
  /** Id of an element that describes the editor (validation errors). */
  describedBy?: string;
  invalid?: boolean;
}

/**
 * CodeMirror 6 with HTML highlighting, line numbers and search.
 * CSP: CodeMirror injects its styles as a <style> element when it lives in the document, which a strict `style-src 'self'`
 * blocks. Inside a shadow root it uses constructable style sheets (`adoptedStyleSheets`) instead, which the policy does not
 * govern, so the editor is mounted in a shadow root and our own rules (editor-shadow.css) are adopted the same way.
 * Its inline `style` changes go through the CSSOM, which is allowed.
 * Tab keeps its normal meaning (moves focus), so keyboard users never get trapped.
 */
export const HtmlEditor = forwardRef<HtmlEditorHandle, HtmlEditorProps>(function HtmlEditor({ value, label, readOnly, onChange, describedBy, invalid }, ref) {
  const host = useRef<HTMLDivElement>(null);
  const view = useRef<EditorView | null>(null);
  const ownSheet = useRef<CSSStyleSheet | null>(null);
  const onChangeRef = useRef(onChange);
  onChangeRef.current = onChange;

  useEffect(() => {
    const attributes: Record<string, string> = { "aria-label": label, "aria-multiline": "true" };
    if (describedBy) attributes["aria-describedby"] = describedBy;
    if (invalid) attributes["aria-invalid"] = "true";
    const shadow = host.current!.shadowRoot ?? host.current!.attachShadow({ mode: "open" });
    shadow.replaceChildren();
    const mount = document.createElement("div");
    shadow.appendChild(mount);
    if (!ownSheet.current) {
      ownSheet.current = new CSSStyleSheet();
      ownSheet.current.replaceSync(shadowCss);
    }
    if (!shadow.adoptedStyleSheets.includes(ownSheet.current)) {
      shadow.adoptedStyleSheets = [...shadow.adoptedStyleSheets, ownSheet.current];
    }
    const editor = new EditorView({
      parent: mount,
      root: shadow,
      doc: value,
      extensions: [
        basicSetup,
        html(),
        EditorView.lineWrapping,
        EditorView.contentAttributes.of(attributes),
        EditorView.editable.of(!readOnly),
        EditorView.updateListener.of((update) => {
          if (update.docChanged) onChangeRef.current(update.state.doc.toString());
        }),
      ],
    });
    view.current = editor;
    return () => {
      editor.destroy();
      view.current = null;
    };
    // The editor is rebuilt only when its static settings change; the text is synced below.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [label, readOnly, describedBy, invalid]);

  // External changes (reload, "Load into editor") replace the document.
  useEffect(() => {
    const editor = view.current;
    if (editor && editor.state.doc.toString() !== value) {
      editor.dispatch({ changes: { from: 0, to: editor.state.doc.length, insert: value } });
    }
  }, [value]);

  useImperativeHandle(ref, () => ({
    insertAtCursor(text: string) {
      const editor = view.current;
      if (!editor) return;
      const range = editor.state.selection.main;
      editor.dispatch({ changes: { from: range.from, to: range.to, insert: text }, selection: { anchor: range.from + text.length }, scrollIntoView: true });
      editor.focus();
    },
    focus() {
      view.current?.focus();
    },
  }));

  return <div className="mail-code" ref={host} />;
});
