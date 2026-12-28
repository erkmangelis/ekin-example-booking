import { useState } from 'react';
import { api, ApiError } from '../lib/api';
import { duration, initials, money } from '../lib/format';
import type { Service } from '../lib/types';
import { Dialog } from '../ui/Dialog';
import { Plus } from '../ui/Icons';
import { useToast } from '../ui/Toast';
import { PageHead, useOwner } from './OwnerApp';

export function ServicesPage() {
  const { services, staff, settings } = useOwner();
  const [editing, setEditing] = useState<Service | 'new' | null>(null);

  return (
    <div className="stack" style={{ '--gap': '18px' } as React.CSSProperties}>
      <PageHead title="Services" subtitle="What customers can book, how long it takes and what it costs." actions={<button type="button" className="btn primary" onClick={() => setEditing('new')}><Plus /> New service</button>} />
      {services.length === 0 ? (
        <div className="card empty"><strong>No services yet</strong>Add your first service so customers can book it.</div>
      ) : (
        <div className="card table-card">
          <table className="table">
            <thead><tr><th>Service</th><th>Duration</th><th className="num">Price</th><th>Team</th><th><span className="sr-only">Status</span></th></tr></thead>
            <tbody>
              {services.map((s) => (
                <tr key={s.id} className={s.isActive ? '' : 'inactive'} onClick={() => setEditing(s)} tabIndex={0} onKeyDown={(e) => e.key === 'Enter' && setEditing(s)}>
                  <td><strong>{s.name}</strong>{s.description && <span className="cell-sub">{s.description}</span>}</td>
                  <td className="tabular">{duration(s.durationMinutes)}{s.bufferMinutes > 0 && <span className="cell-sub">+ {s.bufferMinutes} min buffer</span>}</td>
                  <td className="num tabular">{money(s.priceMinor, settings.currency)}</td>
                  <td>
                    <span className="avatars">
                      {s.staffIds.map((id) => staff.find((p) => p.id === id)).filter(Boolean).map((p) => (
                        <span key={p!.id} className="mini-avatar" style={{ background: `var(--staff-${p!.color})` }} title={p!.name}>{initials(p!.name)}</span>
                      ))}
                    </span>
                  </td>
                  <td>{!s.isActive && <span className="badge">Hidden</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {editing && <ServiceDialog service={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </div>
  );
}

function ServiceDialog({ service, onClose }: { service: Service | null; onClose: () => void }) {
  const { staff, settings, reload } = useOwner();
  const toast = useToast();
  const [form, setForm] = useState({
    name: service?.name ?? '',
    description: service?.description ?? '',
    durationMinutes: service?.durationMinutes ?? 60,
    bufferMinutes: service?.bufferMinutes ?? 0,
    price: service ? (service.priceMinor / 100).toFixed(2) : '',
    isActive: service?.isActive ?? true,
    staffIds: service?.staffIds ?? staff.filter((s) => s.isActive).map((s) => s.id),
  });
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState(false);

  const save = async (event: React.FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    const body = {
      name: form.name, description: form.description || null, durationMinutes: Number(form.durationMinutes), bufferMinutes: Number(form.bufferMinutes),
      priceMinor: Math.round(Number(form.price || 0) * 100), isActive: form.isActive, sortOrder: service?.sortOrder ?? 100, staffIds: form.staffIds,
    };
    try {
      await api(service ? `/v1/owner/services/${service.id}` : '/v1/owner/services', { method: service ? 'PUT' : 'POST', json: body });
      await reload();
      toast(service ? 'Service saved' : 'Service added');
      onClose();
    } catch (e) {
      setError((e as ApiError).message);
      setBusy(false);
    }
  };

  const remove = async () => {
    setBusy(true);
    try {
      await api(`/v1/owner/services/${service!.id}`, { method: 'DELETE' });
      await reload();
      toast('Service removed');
      onClose();
    } catch (e) {
      setError((e as ApiError).message);
      setBusy(false);
    }
  };

  return (
    <Dialog
      title={service ? 'Edit service' : 'New service'}
      onClose={onClose}
      footer={<>
        {service && (confirmDelete
          ? <span className="row grow small">Delete it? Past bookings keep it, hidden.<button type="button" className="btn small danger" onClick={remove} disabled={busy}>Delete</button></span>
          : <button type="button" className="btn danger" style={{ marginRight: 'auto' }} onClick={() => setConfirmDelete(true)}>Delete</button>)}
        <button type="button" className="btn" onClick={onClose}>Cancel</button>
        <button type="submit" form="service-form" className="btn primary" disabled={busy || form.name.trim().length < 2}>{busy && <span className="spinner" />} Save</button>
      </>}
    >
      <form id="service-form" className="stack" style={{ '--gap': '14px' } as React.CSSProperties} onSubmit={save}>
        {error && <div className="notice error" role="alert">{error}</div>}
        <label className="field"><span>Name</span><input className="input" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required maxLength={100} /></label>
        <label className="field"><span>Description <span className="hint">shown to customers</span></span><textarea className="textarea" value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} maxLength={500} /></label>
        <div className="grid-3">
          <label className="field"><span>Duration (min)</span><input className="input" type="number" min={5} max={480} step={5} value={form.durationMinutes} onChange={(e) => setForm({ ...form, durationMinutes: Number(e.target.value) })} /></label>
          <label className="field"><span>Buffer after (min)</span><input className="input" type="number" min={0} max={120} step={5} value={form.bufferMinutes} onChange={(e) => setForm({ ...form, bufferMinutes: Number(e.target.value) })} /></label>
          <label className="field"><span>Price ({settings.currency})</span><input className="input" type="number" min={0} step="0.01" inputMode="decimal" value={form.price} onChange={(e) => setForm({ ...form, price: e.target.value })} /></label>
        </div>
        <fieldset className="fieldset">
          <legend>Who offers it</legend>
          <div className="row wrap">
            {staff.map((p) => (
              <label key={p.id} className="check">
                <input type="checkbox" checked={form.staffIds.includes(p.id)} onChange={(e) => setForm({ ...form, staffIds: e.target.checked ? [...form.staffIds, p.id] : form.staffIds.filter((id) => id !== p.id) })} />
                {p.name}
              </label>
            ))}
          </div>
        </fieldset>
        <label className="check"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /> Customers can book it online</label>
      </form>
    </Dialog>
  );
}
