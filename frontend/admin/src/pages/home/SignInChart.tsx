import { useState } from "react";
import type { SignInDay } from "../../modules/audit/api";
import { Table } from "../../ui/Table";

const W = 640;
const H = 220;
const PAD = { top: 12, right: 8, bottom: 28, left: 36 };

const dayLabel = new Intl.DateTimeFormat(undefined, { month: "short", day: "numeric", timeZone: "UTC" });
const dayLong = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeZone: "UTC" });
const parse = (date: string) => new Date(`${date}T00:00:00Z`);

function niceMax(value: number) {
  if (value <= 4) return 4;
  const step = 10 ** Math.floor(Math.log10(value));
  const max = Math.ceil(value / step) * step;
  return max % 2 === 0 ? max : max + 1; // the middle tick must be a whole number
}

/** Grouped bars per day: solid = sign-ins, hatched = failed. Plain SVG; values on hover/focus and in a data table. */
export function SignInChart({ days }: { days: SignInDay[] }) {
  const [active, setActive] = useState<SignInDay | null>(null);
  const [showTable, setShowTable] = useState(false);

  const max = niceMax(Math.max(0, ...days.flatMap((d) => [d.signIns, d.failed])));
  const plotW = W - PAD.left - PAD.right;
  const plotH = H - PAD.top - PAD.bottom;
  const slot = plotW / Math.max(days.length, 1);
  const barW = Math.min(14, (slot - 6) / 2);
  const y = (v: number) => PAD.top + plotH - (v / max) * plotH;
  const ticks = [0, max / 2, max];
  const labelEvery = days.length > 10 ? 2 : 1;
  const readout = active ?? days[days.length - 1];

  return (
    <div className="dash-chart">
      <ul className="dash-legend" aria-label="Legend">
        <li>
          <span className="dash-swatch dash-swatch--ok" aria-hidden="true" /> Sign-ins
        </li>
        <li>
          <span className="dash-swatch dash-swatch--fail" aria-hidden="true" /> Failed sign-ins (hatched)
        </li>
      </ul>
      <svg className="dash-chart__svg" viewBox={`0 0 ${W} ${H}`} role="group" aria-label="Sign-ins per day" onMouseLeave={() => setActive(null)}>
        <defs>
          <pattern id="dash-hatch" width="4" height="4" patternUnits="userSpaceOnUse" patternTransform="rotate(45)">
            <rect width="2" height="4" className="dash-hatch" />
          </pattern>
        </defs>
        {ticks.map((t) => (
          <g key={t}>
            <line className="dash-grid" x1={PAD.left} x2={W - PAD.right} y1={y(t)} y2={y(t)} />
            <text className="dash-axis" x={PAD.left - 6} y={y(t) + 4} textAnchor="end">
              {t}
            </text>
          </g>
        ))}
        {days.map((d, i) => {
          const x0 = PAD.left + i * slot + (slot - (barW * 2 + 2)) / 2;
          const isActive = active?.date === d.date;
          return (
            <g
              key={d.date}
              className={`dash-day${isActive ? " dash-day--active" : ""}`}
              tabIndex={0}
              role="img"
              aria-label={`${dayLong.format(parse(d.date))}: ${d.signIns} sign-ins, ${d.failed} failed`}
              onMouseEnter={() => setActive(d)}
              onFocus={() => setActive(d)}
              onBlur={() => setActive(null)}
            >
              <rect className="dash-hit" x={PAD.left + i * slot} y={PAD.top} width={slot} height={plotH + PAD.bottom} />
              <rect className="dash-bar dash-bar--ok" x={x0} y={y(d.signIns)} width={barW} height={Math.max(plotH - (y(d.signIns) - PAD.top), 0)} rx="2" />
              <rect className="dash-bar dash-bar--fail" x={x0 + barW + 2} y={y(d.failed)} width={barW} height={Math.max(plotH - (y(d.failed) - PAD.top), 0)} rx="2" />
              <rect className="dash-bar dash-bar--hatch" x={x0 + barW + 2} y={y(d.failed)} width={barW} height={Math.max(plotH - (y(d.failed) - PAD.top), 0)} rx="2" />
              {i % labelEvery === (days.length - 1) % labelEvery && (
                <text className="dash-axis" x={PAD.left + i * slot + slot / 2} y={H - 8} textAnchor="middle">
                  {dayLabel.format(parse(d.date))}
                </text>
              )}
            </g>
          );
        })}
      </svg>
      {readout && (
        <p className="dash-readout" aria-live="off">
          <strong>{dayLong.format(parse(readout.date))}</strong> · {readout.signIns} sign-ins · {readout.failed} failed
        </p>
      )}
      <button type="button" className="ar-button ar-button--secondary" aria-expanded={showTable} onClick={() => setShowTable((v) => !v)}>
        {showTable ? "Hide data table" : "Show data table"}
      </button>
      {showTable && (
        <Table
          columns={[
            { key: "date", header: "Day", render: (d: SignInDay) => dayLong.format(parse(d.date)) },
            { key: "signIns", header: "Sign-ins", numeric: true, render: (d) => d.signIns },
            { key: "failed", header: "Failed sign-ins", numeric: true, render: (d) => d.failed },
          ]}
          rows={[...days].reverse()}
          rowKey={(d) => d.date}
          emptyText="No data."
        />
      )}
    </div>
  );
}
