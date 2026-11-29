import { db } from "@/lib/db";
import { requirePageAccess } from "@/lib/auth";
import { RoleProvider } from "@/components/role-provider";
import { getSettings } from "@/lib/settings";
import { WEEKDAYS, formatDate, toISODate } from "@/lib/dates";
import { addHoliday, deleteHoliday, updateSecuritySettings, updateSettings } from "@/lib/actions/settings";
import { SECURITY_LIMITS } from "@/lib/sign-in-security";
import { addProduct, updateProduct } from "@/lib/actions/utilization";
import { ActionForm, DeleteButton, SubmitButton } from "@/components/ui/forms";
import { Card, Empty, Field, Input, PageHeader, Table, Td, Th } from "@/components/ui";
import { Can } from "@/components/edit-only";

export default async function SettingsPage({ searchParams }: PageProps<"/settings">) {
  const me = await requirePageAccess("settings.view");
  const { year } = (await searchParams) as { year?: string };
  const [settings, holidays, products] = await Promise.all([
    getSettings(),
    db.holiday.findMany({ orderBy: { date: "asc" } }),
    db.product.findMany({ orderBy: [{ sortOrder: "asc" }, { name: "asc" }], include: { _count: { select: { entries: true } } } }),
  ]);
  const years = [...new Set(holidays.map((h) => h.date.getUTCFullYear()))].sort();
  const shown = year ? holidays.filter((h) => String(h.date.getUTCFullYear()) === year) : holidays;

  return (
    <RoleProvider readOnly={!me.permissions.has("settings.manage")}>
    <>
      <PageHeader title="Settings" description="Working calendar and defaults used for capacity and sprint planning." />

      <div className="grid gap-6 lg:grid-cols-2">
        <Card title="Working calendar">
          <ActionForm version={settings.updatedAt.toISOString()} action={updateSettings} className="space-y-4" successMessage="Settings saved." resetOnSuccess={false}>
            <div>
              <span className="text-sm font-medium text-slate-700">Working days</span>
              <div className="mt-2 flex flex-wrap gap-2">
                {WEEKDAYS.map((day, i) => (
                  <label key={day} className="flex items-center gap-1.5 rounded-md border border-slate-300 px-2.5 py-1.5 text-sm">
                    <input type="checkbox" name="workingDays" value={i} defaultChecked={settings.workingDays.includes(i)} />
                    {day.slice(0, 3)}
                  </label>
                ))}
              </div>
            </div>
            <div className="grid gap-4 sm:grid-cols-2">
              <Field label="Default working hours per day" hint="Used to suggest a member's weekly hours.">
                <Input type="number" name="defaultDailyHours" step="0.5" min="0.5" max="24" defaultValue={settings.defaultDailyHours} required />
              </Field>
              <Field label="Default sprint length (days)" hint="Squads and LOBs can override this.">
                <Input type="number" name="defaultSprintLengthDays" min="1" max="365" defaultValue={settings.defaultSprintLengthDays} required />
              </Field>
            </div>
            <SubmitButton>Save settings</SubmitButton>
          </ActionForm>
        </Card>

        <Card title="Sign-in security" className="lg:col-span-2">
          <ActionForm version={settings.updatedAt.toISOString()} action={updateSecuritySettings} className="space-y-4" resetOnSuccess={false}>
            <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
              {(Object.keys(SECURITY_LIMITS) as (keyof typeof SECURITY_LIMITS)[]).map((key) => (
                <Field key={key} label={SECURITY_LIMITS[key].label} hint={`${SECURITY_LIMITS[key].min} to ${SECURITY_LIMITS[key].max}`}>
                  <Input type="number" name={key} min={SECURITY_LIMITS[key].min} max={SECURITY_LIMITS[key].max} step="1" defaultValue={settings[key]} required />
                </Field>
              ))}
            </div>
            <p className="text-xs text-slate-500">
              Passwords need letters and numbers and must differ from the current one; existing passwords change at the next change.
              Every change here is recorded in the audit log.
            </p>
            <SubmitButton>Save sign-in security</SubmitButton>
          </ActionForm>
        </Card>

        <Card title="Products (for utilization)" className="lg:col-span-2">
          <p className="mb-3 text-sm text-slate-600">
            The products members can be recorded on in <strong>Utilization</strong>, in the order of the monthly Excel sheet. Switch a product off
            instead of removing it: its history stays in the reports.
          </p>
          {products.length === 0 ? (
            <Empty>No products yet.</Empty>
          ) : (
            <ul className="divide-y divide-slate-100">
              {products.map((p) => (
                <li key={p.id} className="py-2">
                  <ActionForm version={p.updatedAt.toISOString()} action={updateProduct} className="flex flex-wrap items-center gap-2" resetOnSuccess={false}>
                    <input type="hidden" name="id" value={p.id} />
                    <Input name="sortOrder" type="number" min={0} max={999} step={1} defaultValue={p.sortOrder} className="w-20" aria-label={`Order of ${p.name}`} />
                    <Input name="name" required maxLength={100} defaultValue={p.name} className="min-w-0 flex-1 sm:max-w-xs" aria-label="Product name" />
                    <label className="flex items-center gap-1.5 text-sm text-slate-700">
                      <input type="checkbox" name="active" defaultChecked={p.active} /> Active
                    </label>
                    <span className="text-xs text-slate-400">{p._count.entries} day selection(s)</span>
                    <Can perm="settings.manage"><SubmitButton>Save</SubmitButton></Can>
                  </ActionForm>
                </li>
              ))}
            </ul>
          )}
          <Can perm="settings.manage">
            <ActionForm action={addProduct} className="mt-4 flex flex-wrap items-end gap-2" successMessage="Product added.">
              <Field label="New product" className="min-w-0 flex-1 sm:max-w-xs">
                <Input name="name" required maxLength={100} placeholder="e.g. FATORTY OMAN" />
              </Field>
              <SubmitButton>Add product</SubmitButton>
            </ActionForm>
          </Can>
        </Card>

        <Card title="Public holidays">
          <Can perm="settings.manage">
          <ActionForm action={addHoliday} className="mb-4 grid gap-3 sm:grid-cols-[10rem_1fr_auto] sm:items-end">
            <Field label="Date">
              <Input type="date" name="date" required />
            </Field>
            <Field label="Name">
              <Input name="name" placeholder="e.g. National Day" required />
            </Field>
            <SubmitButton>Add</SubmitButton>
          </ActionForm>
          </Can>

          {years.length > 1 && (
            <form className="mb-3 flex items-center gap-2 text-sm">
              <span className="text-slate-500">Year:</span>
              <select name="year" defaultValue={year ?? ""} className="rounded-md border border-slate-300 px-2 py-1">
                <option value="">All</option>
                {years.map((y) => (
                  <option key={y} value={y}>{y}</option>
                ))}
              </select>
              <button className="rounded-md border border-slate-300 px-2 py-1">Filter</button>
            </form>
          )}

          {shown.length === 0 ? (
            <Empty>No holidays added.</Empty>
          ) : (
            <Table>
              <thead>
                <tr>
                  <Th>Date</Th>
                  <Th>Day</Th>
                  <Th>Name</Th>
                  <Th />
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {shown.map((h) => (
                  <tr key={h.id}>
                    <Td>
                      <time dateTime={toISODate(h.date)}>{formatDate(h.date)}</time>
                    </Td>
                    <Td>{WEEKDAYS[h.date.getUTCDay()]}</Td>
                    <Td>{h.name}</Td>
                    <Td className="text-right">
                      <DeleteButton action={deleteHoliday} id={h.id} confirmText={`Delete holiday "${h.name}"?`} />
                    </Td>
                  </tr>
                ))}
              </tbody>
            </Table>
          )}
        </Card>
      </div>
    </>
    </RoleProvider>
  );
}
