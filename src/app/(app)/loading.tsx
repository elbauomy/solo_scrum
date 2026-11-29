/**
 * Shown at once while a page is being prepared on the server, so a click always gets an answer. The menu stays as it is.
 */
export default function Loading() {
  return (
    <div role="status" aria-live="polite" className="animate-pulse">
      <span className="sr-only">Loading…</span>
      <div className="mb-2 h-7 w-56 rounded-lg bg-slate-200" />
      <div className="mb-8 h-4 w-96 max-w-full rounded bg-slate-100" />
      <div className="mb-6 grid grid-cols-2 gap-4 lg:grid-cols-4">
        {[0, 1, 2, 3].map((i) => (
          <div key={i} className="h-20 rounded-xl border border-slate-200/80 bg-white" />
        ))}
      </div>
      <div className="rounded-xl border border-slate-200/80 bg-white p-5">
        <div className="mb-4 h-4 w-40 rounded bg-slate-200" />
        {[0, 1, 2, 3, 4, 5].map((i) => (
          <div key={i} className="mb-3 h-3 rounded bg-slate-100" style={{ width: `${90 - i * 8}%` }} />
        ))}
      </div>
    </div>
  );
}
