import { useCallback, useEffect, useState } from 'react';
import * as signalR from '@microsoft/signalr';
import {
  Bot,
  Calendar,
  LayoutDashboard,
  LogOut,
  MessageSquare,
  Package,
  Palette,
  QrCode,
  Send,
  Settings,
  ShieldCheck,
  Sparkles,
  Trash2,
  UserCheck,
} from 'lucide-react';
import {
  apiFetch,
  type AiConfigData,
  type AppointmentItem,
  type AuditLogItem,
  type AuthUser,
  type CatalogItem,
  type ChatMessage,
  type ContactItem,
  type DashboardStats,
  type TemplateOption,
  type TenantInfo,
} from './api';

type TabKey = 'dashboard' | 'inbox' | 'catalog' | 'appointments' | 'config';

const PALETTE_PRESETS = [
  { name: '💈 Barbería Dorada', primary: '#d97706', bg: '#14110f', surface: '#1f1a17', accent: '#f59e0b' },
  { name: '💅 Salón Rosa', primary: '#ec4899', bg: '#1a0f18', surface: '#261624', accent: '#f472b6' },
  { name: '👕 Moda Violeta', primary: '#8b5cf6', bg: '#110e1c', surface: '#1c172e', accent: '#a78bfa' },
  { name: '🏠 Inmobiliaria Esmeralda', primary: '#10b981', bg: '#091714', surface: '#102520', accent: '#34d399' },
  { name: '🏥 Clínica Cian', primary: '#06b6d4', bg: '#08161d', surface: '#0f242e', accent: '#22d3ee' },
  { name: '🚀 Azul Tech', primary: '#4f8cff', bg: '#0b1020', surface: '#131b31', accent: '#22c55e' },
];

function applyPalette(primary?: string, bg?: string, surface?: string, accent?: string) {
  const root = document.documentElement.style;
  if (primary) {
    root.setProperty('--primary', primary);
    root.setProperty('--primary-hover', primary);
  }
  if (bg) root.setProperty('--bg', bg);
  if (surface) root.setProperty('--surface', surface);
  if (accent) root.setProperty('--success', accent);
}

export function App() {
  const [token, setToken] = useState<string | null>(() => localStorage.getItem('an_token'));
  const [user, setUser] = useState<AuthUser | null>(null);
  const [tenant, setTenant] = useState<TenantInfo | null>(null);
  const [tab, setTab] = useState<TabKey>('dashboard');
  const [notice, setNotice] = useState<string>('');
  const [error, setError] = useState<string>('');

  // Auth form state
  const [authMode, setAuthMode] = useState<'login' | 'register'>('register');
  const [templates, setTemplates] = useState<TemplateOption[]>([]);
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [businessName, setBusinessName] = useState('');
  const [ownerName, setOwnerName] = useState('');
  const [regBotPhone, setRegBotPhone] = useState('');
  const [regGeminiKey, setRegGeminiKey] = useState('');
  const [businessType, setBusinessType] = useState<number>(0);

  // App data
  const [stats, setStats] = useState<DashboardStats | null>(null);
  const [catalog, setCatalog] = useState<CatalogItem[]>([]);
  const [contacts, setContacts] = useState<ContactItem[]>([]);
  const [selectedContactId, setSelectedContactId] = useState<string | null>(null);
  const [messages, setMessages] = useState<ChatMessage[]>([]);
  const [appointments, setAppointments] = useState<AppointmentItem[]>([]);
  const [aiConfig, setAiConfig] = useState<AiConfigData | null>(null);
  const [auditLogs, setAuditLogs] = useState<AuditLogItem[]>([]);
  const [newGeminiKey, setNewGeminiKey] = useState('');
  const [qrData, setQrData] = useState<{ connected: boolean; state: string; qrBase64?: string | null } | null>(null);

  // Inputs
  const [replyText, setReplyText] = useState('');
  const [simInput, setSimInput] = useState('');
  const [simReply, setSimReply] = useState('');
  const [newItem, setNewItem] = useState({ name: '', category: 'General', description: '', price: '20', durationMinutes: '30', stock: '', attributesJson: '{}' });

  useEffect(() => {
    apiFetch<TemplateOption[]>('/api/auth/templates').then(setTemplates).catch(() => {});
  }, []);

  const loadAll = useCallback(async (jwt: string) => {
    try {
      const me = await apiFetch<{ user: AuthUser; tenant: TenantInfo | null }>('/api/auth/me', {}, jwt);
      setUser(me.user);
      setTenant(me.tenant);
      if (me.tenant) {
        const [d, cat, cts, appts, cfg, audits] = await Promise.all([
          apiFetch<DashboardStats>('/api/dashboard', {}, jwt),
          apiFetch<CatalogItem[]>('/api/catalog', {}, jwt),
          apiFetch<ContactItem[]>('/api/contacts', {}, jwt),
          apiFetch<AppointmentItem[]>('/api/appointments', {}, jwt),
          apiFetch<AiConfigData>('/api/ai-config', {}, jwt),
          apiFetch<AuditLogItem[]>('/api/security/audit', {}, jwt).catch(() => []),
        ]);
        setStats(d);
        setCatalog(cat);
        setContacts(cts);
        setAppointments(appts);
        setAiConfig(cfg);
        setAuditLogs(audits);
      }
    } catch {
      localStorage.removeItem('an_token');
      setToken(null);
    }
  }, []);

  useEffect(() => {
    if (aiConfig) {
      applyPalette(aiConfig.primaryColor, aiConfig.backgroundColor, aiConfig.surfaceColor, aiConfig.accentColor);
    } else if (tenant) {
      applyPalette(tenant.primaryColor, tenant.backgroundColor, tenant.surfaceColor, tenant.accentColor);
    }
  }, [aiConfig, tenant]);

  useEffect(() => {
    if (token) loadAll(token);
  }, [token, loadAll]);

  // SignalR conexión en tiempo real para nuevos mensajes
  useEffect(() => {
    if (!token || !tenant) return;
    const conn = new signalR.HubConnectionBuilder()
      .withUrl(`/hubs/inbox?access_token=${encodeURIComponent(token)}`)
      .withAutomaticReconnect()
      .build();

    conn.on('NewMessage', (msg: ChatMessage) => {
      if (msg.contactId === selectedContactId) {
        setMessages((prev) => [...prev, msg]);
      }
      loadAll(token);
    });

    conn.start().catch(() => {});
    return () => {
      conn.stop().catch(() => {});
    };
  }, [token, tenant, selectedContactId, loadAll]);

  const selectContact = async (contactId: string) => {
    setSelectedContactId(contactId);
    if (!token) return;
    const msgs = await apiFetch<ChatMessage[]>(`/api/contacts/${contactId}/messages`, {}, token);
    setMessages(msgs);
  };

  const handleAuthSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    try {
      if (authMode === 'login') {
        const res = await apiFetch<{ token: string }>('/api/auth/login', {
          method: 'POST',
          body: JSON.stringify({ email, password }),
        });
        localStorage.setItem('an_token', res.token);
        setToken(res.token);
      } else {
        const res = await apiFetch<{ token: string }>('/api/auth/register-business', {
          method: 'POST',
          body: JSON.stringify({
            businessName,
            businessType,
            ownerName,
            ownerEmail: email,
            ownerPassword: password,
            whatsAppAutomationPhone: regBotPhone,
            geminiApiKey: regGeminiKey,
          }),
        });
        localStorage.setItem('an_token', res.token);
        setToken(res.token);
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Error de autenticación');
    }
  };

  const logout = () => {
    localStorage.removeItem('an_token');
    setToken(null);
    setUser(null);
    setTenant(null);
  };

  const handleAddCatalog = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!token) return;
    await apiFetch('/api/catalog', {
      method: 'POST',
      body: JSON.stringify({
        name: newItem.name,
        category: newItem.category,
        description: newItem.description,
        price: Number(newItem.price) || 0,
        currency: 'USD',
        durationMinutes: newItem.durationMinutes ? Number(newItem.durationMinutes) : null,
        stock: newItem.stock ? Number(newItem.stock) : null,
        attributesJson: newItem.attributesJson || '{}',
        isActive: true,
      }),
    }, token);
    setNewItem({ name: '', category: 'General', description: '', price: '20', durationMinutes: '30', stock: '', attributesJson: '{}' });
    setNotice('Ítem agregado al catálogo.');
    loadAll(token);
  };

  const handleDeleteCatalog = async (id: string) => {
    if (!token) return;
    await apiFetch(`/api/catalog/${id}`, { method: 'DELETE' }, token);
    loadAll(token);
  };

  const handleSendHuman = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!token || !selectedContactId || !replyText.trim()) return;
    await apiFetch(`/api/contacts/${selectedContactId}/messages`, {
      method: 'POST',
      body: JSON.stringify({ text: replyText }),
    }, token);
    setReplyText('');
    await selectContact(selectedContactId);
    loadAll(token);
  };

  const toggleBotPause = async (c: ContactItem) => {
    if (!token) return;
    await apiFetch(`/api/contacts/${c.id}`, {
      method: 'PATCH',
      body: JSON.stringify({ botPaused: !c.botPaused }),
    }, token);
    loadAll(token);
  };

  const handleEraseContact = async (c: ContactItem) => {
    if (!token) return;
    if (!window.confirm(`¿Borrar definitivamente a ${c.name}, su historial de mensajes y citas (Derecho al olvido)?`)) return;
    await apiFetch(`/api/contacts/${c.id}`, { method: 'DELETE' }, token);
    setSelectedContactId(null);
    setMessages([]);
    setNotice(`Datos de ${c.name} eliminados permanentemente.`);
    loadAll(token);
  };

  const handleSimulate = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!token || !simInput.trim()) return;
    setSimReply('Pensando...');
    try {
      const res = await apiFetch<{ reply: string }>('/api/chat/simulate', {
        method: 'POST',
        body: JSON.stringify({ message: simInput }),
      }, token);
      setSimReply(res.reply);
      setSimInput('');
      loadAll(token);
    } catch (err) {
      setSimReply(err instanceof Error ? err.message : 'Error');
    }
  };

  const handleSaveConfig = async (e: React.FormEvent, clearKey = false) => {
    e.preventDefault();
    if (!token || !aiConfig) return;
    await apiFetch('/api/ai-config', {
      method: 'PUT',
      body: JSON.stringify({
        assistantName: aiConfig.assistantName,
        tone: aiConfig.tone,
        systemPrompt: aiConfig.systemPrompt,
        businessHoursJson: aiConfig.businessHoursJson,
        outOfHoursMessage: aiConfig.outOfHoursMessage,
        faqsJson: aiConfig.faqsJson,
        isBotEnabled: aiConfig.isBotEnabled,
        morningSummaryHour: aiConfig.morningSummaryHour,
        reminderMinutesBefore: aiConfig.reminderMinutesBefore,
        phone: aiConfig.phone,
        whatsAppAutomationPhone: aiConfig.whatsAppAutomationPhone,
        ownerWhatsAppJid: aiConfig.ownerWhatsAppJid,
        address: aiConfig.address,
        geminiApiKey: clearKey ? '' : newGeminiKey,
        clearGeminiApiKey: clearKey,
        geminiModel: aiConfig.geminiModel,
        dataRetentionDays: aiConfig.dataRetentionDays,
        privacyNotice: aiConfig.privacyNotice,
        primaryColor: aiConfig.primaryColor,
        backgroundColor: aiConfig.backgroundColor,
        surfaceColor: aiConfig.surfaceColor,
        accentColor: aiConfig.accentColor,
        logoUrl: aiConfig.logoUrl,
      }),
    }, token);
    setNewGeminiKey('');
    setNotice(clearKey ? 'API Key propia eliminada.' : 'Configuración de IA, WhatsApp y Privacidad guardada.');
    loadAll(token);
  };

  const handleConnectWhatsApp = async () => {
    if (!token) return;
    const res = await apiFetch<{ connected: boolean; state: string; qrBase64?: string | null; rawError?: string }>(
      '/api/whatsapp/connect',
      { method: 'POST' },
      token,
    );
    setQrData(res);
    if (res.rawError) setError(res.rawError);
  };

  const handleApptStatus = async (id: string, status: number) => {
    if (!token) return;
    await apiFetch(`/api/appointments/${id}/status`, {
      method: 'PATCH',
      body: JSON.stringify({ status }),
    }, token);
    loadAll(token);
  };

  if (!token) {
    return (
      <div className="auth-shell">
        <div className="auth-card">
          <h1 className="brand-title">🤖 Asistente Negocios IA</h1>
          <p className="muted">Crea tu asistente comercial por WhatsApp para cualquier rubro en 2 minutos.</p>

          <div className="tabs-inline">
            <button type="button" className={authMode === 'register' ? 'active' : ''} onClick={() => setAuthMode('register')}>
              Crear Negocio
            </button>
            <button type="button" className={authMode === 'login' ? 'active' : ''} onClick={() => setAuthMode('login')}>
              Iniciar Sesión
            </button>
          </div>

          {error && <div className="alert error">{error}</div>}

          <form onSubmit={handleAuthSubmit}>
            {authMode === 'register' && (
              <>
                <div className="field">
                  <label>Elige el rubro de tu negocio (precarga catálogo y personalidad)</label>
                  <div className="template-grid">
                    {templates.map((t) => (
                      <button
                        key={t.type}
                        type="button"
                        className={`template-btn ${businessType === t.value ? 'selected' : ''}`}
                        onClick={() => setBusinessType(t.value)}
                      >
                        <div style={{ fontSize: '1.3rem' }}>{t.icon}</div>
                        <div>{t.label}</div>
                      </button>
                    ))}
                  </div>
                </div>
                <div className="field">
                  <label>Nombre del negocio</label>
                  <input required value={businessName} onChange={(e) => setBusinessName(e.target.value)} placeholder="Ej. Barbería El Clásico / Inmobiliaria Norte" />
                </div>
                <div className="field">
                  <label>Tu nombre</label>
                  <input required value={ownerName} onChange={(e) => setOwnerName(e.target.value)} placeholder="Ej. Henrry Ojeda" />
                </div>
                <div className="field">
                  <label>Número WhatsApp propio para el Bot (opcional)</label>
                  <input value={regBotPhone} onChange={(e) => setRegBotPhone(e.target.value)} placeholder="Ej. +584121234567" />
                </div>
                <div className="field">
                  <label>API Key de Gemini propia de tu empresa (opcional, cifrada AES-256)</label>
                  <input type="password" value={regGeminiKey} onChange={(e) => setRegGeminiKey(e.target.value)} placeholder="AIza..." />
                </div>
              </>
            )}
            <div className="field">
              <label>Correo electrónico</label>
              <input type="email" required value={email} onChange={(e) => setEmail(e.target.value)} placeholder="correo@negocio.com" />
            </div>
            <div className="field">
              <label>Contraseña</label>
              <input type="password" required value={password} onChange={(e) => setPassword(e.target.value)} placeholder="••••••••" />
            </div>
            <button className="btn" style={{ width: '100%' }} type="submit">
              {authMode === 'register' ? 'Crear Asistente ahora' : 'Entrar al Panel'}
            </button>
          </form>
        </div>
      </div>
    );
  }

  const activeContact = contacts.find((c) => c.id === selectedContactId) || null;

  return (
    <div className="layout">
      <aside className="sidebar">
        <div style={{ padding: '6px 10px 14px', borderBottom: '1px solid var(--border)', marginBottom: 8 }}>
          <div style={{ fontWeight: 700, fontSize: '1.05rem' }}>🤖 {tenant?.name || 'SuperAdmin'}</div>
          <div className="muted" style={{ fontSize: '0.78rem' }}>{tenant?.businessType || user?.role} · {user?.email}</div>
        </div>
        <button className={`nav-btn ${tab === 'dashboard' ? 'active' : ''}`} onClick={() => setTab('dashboard')}><LayoutDashboard size={18} /> Dashboard</button>
        <button className={`nav-btn ${tab === 'inbox' ? 'active' : ''}`} onClick={() => setTab('inbox')}><MessageSquare size={18} /> Chats & CRM</button>
        <button className={`nav-btn ${tab === 'catalog' ? 'active' : ''}`} onClick={() => setTab('catalog')}><Package size={18} /> Catálogo</button>
        <button className={`nav-btn ${tab === 'appointments' ? 'active' : ''}`} onClick={() => setTab('appointments')}><Calendar size={18} /> Agenda / Citas</button>
        <button className={`nav-btn ${tab === 'config' ? 'active' : ''}`} onClick={() => setTab('config')}><Settings size={18} /> IA & WhatsApp</button>
        <div style={{ marginTop: 'auto' }}>
          <button className="nav-btn" style={{ width: '100%' }} onClick={logout}><LogOut size={18} /> Salir</button>
        </div>
      </aside>

      <main className="main">
        {notice && <div className="alert" onClick={() => setNotice('')}>{notice}</div>}
        {error && <div className="alert error" onClick={() => setError('')}>{error}</div>}

        {tab === 'dashboard' && (
          <>
            <h2 style={{ marginTop: 0 }}>Resumen del Negocio</h2>
            <div className="grid-4">
              <div className="card"><div className="muted">Leads / Clientes</div><div className="stat-val">{stats?.totalContacts ?? 0}</div></div>
              <div className="card"><div className="muted">Citas Próximas</div><div className="stat-val">{stats?.upcomingAppts ?? 0}</div></div>
              <div className="card"><div className="muted">Mensajes Hoy (IA)</div><div className="stat-val">{stats?.todayMessages ?? 0} ({stats?.aiMessages ?? 0})</div></div>
              <div className="card"><div className="muted">Ítems en Catálogo</div><div className="stat-val">{stats?.activeCatalog ?? 0}</div></div>
            </div>

            <div className="card">
              <h3 style={{ marginTop: 0, display: 'flex', alignItems: 'center', gap: 8 }}><Sparkles size={18} /> Probar tu Asistente IA aquí (Simulador)</h3>
              <p className="muted">Prueba cómo responde tu asistente consultando tu catálogo real y agendando citas antes de conectar WhatsApp.</p>
              <form onSubmit={handleSimulate} style={{ display: 'flex', gap: 8 }}>
                <input
                  style={{ flex: 1, padding: '10px 12px', borderRadius: 10, border: '1px solid var(--border)', background: '#0d1428' }}
                  value={simInput}
                  onChange={(e) => setSimInput(e.target.value)}
                  placeholder="Ej: Hola, ¿qué servicios tienen y qué horarios libres hay mañana?"
                />
                <button className="btn" type="submit"><Send size={16} /> Probar</button>
              </form>
              {simReply && (
                <div style={{ marginTop: 12, padding: 12, borderRadius: 10, background: 'var(--surface-2)', whiteSpace: 'pre-wrap' }}>
                  <strong>{aiConfig?.assistantName || 'Asistente'}:</strong> {simReply}
                </div>
              )}
            </div>
          </>
        )}

        {tab === 'inbox' && (
          <div className="inbox-grid">
            <div className="card contact-list" style={{ marginBottom: 0 }}>
              <h3 style={{ margin: '0 0 8px' }}>Conversaciones ({contacts.length})</h3>
              {contacts.length === 0 && <div className="muted">Aún no hay chats. Prueba el simulador en Dashboard o conecta WhatsApp.</div>}
              {contacts.map((c) => (
                <div key={c.id} className={`contact-item ${selectedContactId === c.id ? 'active' : ''}`} onClick={() => selectContact(c.id)}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                    <strong>{c.name}</strong>
                    <span className={`badge ${c.botPaused ? 'warn' : 'ok'}`}>{c.botPaused ? 'Humano' : 'IA'}</span>
                  </div>
                  <div className="muted" style={{ fontSize: '0.78rem' }}>{c.stage} · {c.phone}</div>
                  <div className="muted" style={{ fontSize: '0.8rem', marginTop: 4, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{c.lastMessage}</div>
                </div>
              ))}
            </div>

            <div className="card chat-pane" style={{ marginBottom: 0 }}>
              {activeContact ? (
                <>
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', borderBottom: '1px solid var(--border)', paddingBottom: 10 }}>
                    <div>
                      <strong>{activeContact.name}</strong> <span className="badge">{activeContact.stage}</span>
                      <div className="muted" style={{ fontSize: '0.8rem' }}>{activeContact.notes || activeContact.phone}</div>
                    </div>
                    <div style={{ display: 'flex', gap: 8 }}>
                      <button className={`btn sm ${activeContact.botPaused ? 'success' : 'secondary'}`} onClick={() => toggleBotPause(activeContact)}>
                        {activeContact.botPaused ? <><Bot size={15} /> Reactivar IA</> : <><UserCheck size={15} /> Tomar Control Humano</>}
                      </button>
                      <button className="btn danger sm" title="Borrar datos del cliente (Privacidad)" onClick={() => handleEraseContact(activeContact)}>
                        <Trash2 size={14} />
                      </button>
                    </div>
                  </div>
                  <div className="chat-messages">
                    {messages.map((m) => (
                      <div key={m.id} className={`bubble ${m.sender}`}>
                        <div style={{ fontSize: '0.7rem', opacity: 0.75, marginBottom: 2 }}>{m.sender}</div>
                        {m.content}
                      </div>
                    ))}
                  </div>
                  <form onSubmit={handleSendHuman} style={{ display: 'flex', gap: 8, paddingTop: 10, borderTop: '1px solid var(--border)' }}>
                    <input
                      style={{ flex: 1, padding: '10px 12px', borderRadius: 10, border: '1px solid var(--border)', background: '#0d1428' }}
                      value={replyText}
                      onChange={(e) => setReplyText(e.target.value)}
                      placeholder="Responder manualmente por WhatsApp (pausa el bot)..."
                    />
                    <button className="btn" type="submit"><Send size={16} /> Enviar</button>
                  </form>
                </>
              ) : (
                <div className="muted" style={{ margin: 'auto' }}>Selecciona una conversación a la izquierda.</div>
              )}
            </div>
          </div>
        )}

        {tab === 'catalog' && (
          <>
            <h2 style={{ marginTop: 0 }}>Catálogo de Productos / Servicios / Propiedades</h2>
            <div className="card">
              <form onSubmit={handleAddCatalog} style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(170px, 1fr))', gap: 10 }}>
                <input required placeholder="Nombre" value={newItem.name} onChange={(e) => setNewItem({ ...newItem, name: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                <input placeholder="Categoría" value={newItem.category} onChange={(e) => setNewItem({ ...newItem, category: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                <input type="number" step="0.01" placeholder="Precio USD" value={newItem.price} onChange={(e) => setNewItem({ ...newItem, price: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                <input type="number" placeholder="Duración (min)" value={newItem.durationMinutes} onChange={(e) => setNewItem({ ...newItem, durationMinutes: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                <input type="number" placeholder="Stock (opcional)" value={newItem.stock} onChange={(e) => setNewItem({ ...newItem, stock: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                <input placeholder="Descripción breve" value={newItem.description} onChange={(e) => setNewItem({ ...newItem, description: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                <button className="btn" type="submit">+ Agregar</button>
              </form>
            </div>
            <div className="card">
              <table className="table">
                <thead>
                  <tr><th>Nombre</th><th>Categoría</th><th>Precio</th><th>Duración / Stock</th><th></th></tr>
                </thead>
                <tbody>
                  {catalog.map((item) => (
                    <tr key={item.id}>
                      <td><strong>{item.name}</strong><div className="muted" style={{ fontSize: '0.8rem' }}>{item.description}</div></td>
                      <td><span className="badge">{item.category}</span></td>
                      <td>{item.currency} {item.price}</td>
                      <td className="muted">{item.durationMinutes ? `${item.durationMinutes} min` : '—'} / {item.stock ?? '∞'}</td>
                      <td><button className="btn danger sm" onClick={() => handleDeleteCatalog(item.id)}><Trash2 size={14} /></button></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </>
        )}

        {tab === 'appointments' && (
          <>
            <h2 style={{ marginTop: 0 }}>Agenda y Citas Confirmadas</h2>
            <div className="card">
              <table className="table">
                <thead>
                  <tr><th>Fecha / Hora</th><th>Cliente</th><th>Servicio / Motivo</th><th>Estado</th><th>Acciones</th></tr>
                </thead>
                <tbody>
                  {appointments.length === 0 && (
                    <tr><td colSpan={5} className="muted">Sin citas registradas aún.</td></tr>
                  )}
                  {appointments.map((a) => (
                    <tr key={a.id}>
                      <td>{new Date(a.startUtc).toLocaleString()}</td>
                      <td><strong>{a.contactName}</strong><div className="muted" style={{ fontSize: '0.78rem' }}>{a.contactPhone}</div></td>
                      <td>{a.title}</td>
                      <td><span className={`badge ${a.status === 'Confirmada' ? 'ok' : a.status === 'Cancelada' ? 'err' : 'warn'}`}>{a.status}</span></td>
                      <td style={{ display: 'flex', gap: 6 }}>
                        <button className="btn success sm" onClick={() => handleApptStatus(a.id, 3)}>Completar</button>
                        <button className="btn danger sm" onClick={() => handleApptStatus(a.id, 2)}>Cancelar</button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </>
        )}

        {tab === 'config' && aiConfig && (
          <>
            <h2 style={{ marginTop: 0 }}>IA, WhatsApp Propio, Seguridad y Privacidad</h2>
            <div className="card">
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 10 }}>
                <div>
                  <h3 style={{ margin: 0, display: 'flex', alignItems: 'center', gap: 8 }}>
                    <QrCode size={18} /> WhatsApp Dedicado ({aiConfig.whatsAppAutomationPhone || aiConfig.evolutionInstanceName})
                    {aiConfig.webhookProtected && <span className="badge ok">Webhook Cifrado</span>}
                  </h3>
                  <div className="muted">Cada empresa usa su propia instancia aislada y su propio número de WhatsApp para la automatización.</div>
                </div>
                <button className="btn" onClick={handleConnectWhatsApp}>Generar QR / Verificar Estado</button>
              </div>
              {qrData && (
                <div style={{ marginTop: 14 }}>
                  <span className={`badge ${qrData.connected ? 'ok' : 'warn'}`}>Estado: {qrData.state}</span>
                  {qrData.qrBase64 && (
                    <div style={{ marginTop: 12 }}>
                      <img src={qrData.qrBase64.startsWith('data:') ? qrData.qrBase64 : `data:image/png;base64,${qrData.qrBase64}`} alt="QR WhatsApp" style={{ width: 230, borderRadius: 12, background: '#fff', padding: 8 }} />
                    </div>
                  )}
                </div>
              )}
            </div>

            <form className="card" onSubmit={(e) => handleSaveConfig(e, false)}>
              <h3 style={{ marginTop: 0, display: 'flex', alignItems: 'center', gap: 8 }}><ShieldCheck size={18} /> Clave Gemini Propia (BYOK) y Línea de Automatización</h3>
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12 }}>
                <div className="field">
                  <label>Número WhatsApp propio de automatización (Bot)</label>
                  <input value={aiConfig.whatsAppAutomationPhone} onChange={(e) => setAiConfig({ ...aiConfig, whatsAppAutomationPhone: e.target.value })} placeholder="+584121234567" />
                </div>
                <div className="field">
                  <label>WhatsApp del Dueño (resumen matutino y alertas)</label>
                  <input value={aiConfig.ownerWhatsAppJid} onChange={(e) => setAiConfig({ ...aiConfig, ownerWhatsAppJid: e.target.value })} placeholder="584129876543" />
                </div>
                <div className="field">
                  <label>
                    Gemini API Key de esta empresa (cifrada AES-256-GCM){' '}
                    {aiConfig.hasCustomGeminiKey && <span className="badge ok">Activa: {aiConfig.geminiKeyHint}</span>}
                  </label>
                  <input
                    type="password"
                    value={newGeminiKey}
                    onChange={(e) => setNewGeminiKey(e.target.value)}
                    placeholder={aiConfig.hasCustomGeminiKey ? 'Dejar vacío para mantener la clave actual' : 'Pega aquí tu AIza...'}
                  />
                </div>
                <div className="field">
                  <label>Modelo Gemini (opcional)</label>
                  <input value={aiConfig.geminiModel} onChange={(e) => setAiConfig({ ...aiConfig, geminiModel: e.target.value })} placeholder="gemini-3.5-flash-lite" />
                </div>
                <div className="field">
                  <label>Nombre del Asistente</label>
                  <input value={aiConfig.assistantName} onChange={(e) => setAiConfig({ ...aiConfig, assistantName: e.target.value })} />
                </div>
                <div className="field">
                  <label>Tono de voz</label>
                  <input value={aiConfig.tone} onChange={(e) => setAiConfig({ ...aiConfig, tone: e.target.value })} />
                </div>
                <div className="field">
                  <label>Dirección del negocio</label>
                  <input value={aiConfig.address} onChange={(e) => setAiConfig({ ...aiConfig, address: e.target.value })} />
                </div>
                <div className="field">
                  <label>Retención automática de chats (días — Privacidad)</label>
                  <input type="number" min={7} max={3650} value={aiConfig.dataRetentionDays} onChange={(e) => setAiConfig({ ...aiConfig, dataRetentionDays: Number(e.target.value) || 90 })} />
                </div>
              </div>
              <div className="field">
                <label>Aviso de Privacidad del negocio</label>
                <input value={aiConfig.privacyNotice} onChange={(e) => setAiConfig({ ...aiConfig, privacyNotice: e.target.value })} />
              </div>
              <div className="field">
                <label>Instrucciones del sistema (Prompt del negocio)</label>
                <textarea rows={4} value={aiConfig.systemPrompt} onChange={(e) => setAiConfig({ ...aiConfig, systemPrompt: e.target.value })} />
              </div>
              <div className="field">
                <label>Horarios de atención (JSON por día)</label>
                <input value={aiConfig.businessHoursJson} onChange={(e) => setAiConfig({ ...aiConfig, businessHoursJson: e.target.value })} />
              </div>

              <div style={{ borderTop: '1px solid var(--border)', marginTop: 14, paddingTop: 14 }}>
                <h3 style={{ marginTop: 0, display: 'flex', alignItems: 'center', gap: 8 }}><Palette size={18} /> Paleta de Colores y Marca de la Empresa</h3>
                <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, marginBottom: 12 }}>
                  {PALETTE_PRESETS.map((p) => (
                    <button
                      key={p.name}
                      type="button"
                      className="btn secondary sm"
                      onClick={() => setAiConfig({ ...aiConfig, primaryColor: p.primary, backgroundColor: p.bg, surfaceColor: p.surface, accentColor: p.accent })}
                    >
                      <span style={{ width: 10, height: 10, borderRadius: '50%', background: p.primary, display: 'inline-block' }} />
                      {p.name}
                    </button>
                  ))}
                </div>
                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(140px, 1fr))', gap: 12 }}>
                  <div className="field">
                    <label>Color Primario</label>
                    <input type="color" value={aiConfig.primaryColor || '#4f8cff'} onChange={(e) => setAiConfig({ ...aiConfig, primaryColor: e.target.value })} style={{ height: 42, padding: 4 }} />
                  </div>
                  <div className="field">
                    <label>Fondo Principal</label>
                    <input type="color" value={aiConfig.backgroundColor || '#0b1020'} onChange={(e) => setAiConfig({ ...aiConfig, backgroundColor: e.target.value })} style={{ height: 42, padding: 4 }} />
                  </div>
                  <div className="field">
                    <label>Tarjetas / Paneles</label>
                    <input type="color" value={aiConfig.surfaceColor || '#131b31'} onChange={(e) => setAiConfig({ ...aiConfig, surfaceColor: e.target.value })} style={{ height: 42, padding: 4 }} />
                  </div>
                  <div className="field">
                    <label>Color de Acento</label>
                    <input type="color" value={aiConfig.accentColor || '#22c55e'} onChange={(e) => setAiConfig({ ...aiConfig, accentColor: e.target.value })} style={{ height: 42, padding: 4 }} />
                  </div>
                </div>
                <div className="field">
                  <label>URL del Logo de la empresa (opcional)</label>
                  <input value={aiConfig.logoUrl || ''} onChange={(e) => setAiConfig({ ...aiConfig, logoUrl: e.target.value })} placeholder="https://..." />
                </div>
              </div>
              <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 10, marginTop: 12 }}>
                <label style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer' }}>
                  <input type="checkbox" checked={aiConfig.isBotEnabled} onChange={(e) => setAiConfig({ ...aiConfig, isBotEnabled: e.target.checked })} />
                  Asistente IA activo automáticamente en WhatsApp
                </label>
                <div style={{ display: 'flex', gap: 8 }}>
                  {aiConfig.hasCustomGeminiKey && (
                    <button className="btn danger sm" type="button" onClick={(e) => handleSaveConfig(e, true)}>Quitar Key Propia</button>
                  )}
                  <button className="btn" type="submit">Guardar Configuración</button>
                </div>
              </div>
            </form>

            <div className="card">
              <h3 style={{ marginTop: 0 }}>Registro de Auditoría y Seguridad (Últimos eventos)</h3>
              {auditLogs.length === 0 ? (
                <div className="muted">Sin eventos de auditoría registrados todavía.</div>
              ) : (
                <table className="table">
                  <thead><tr><th>Fecha</th><th>Acción</th><th>Detalle</th></tr></thead>
                  <tbody>
                    {auditLogs.slice(0, 12).map((a) => (
                      <tr key={a.id}>
                        <td className="muted">{new Date(a.createdAtUtc).toLocaleString()}</td>
                        <td><span className="badge">{a.action}</span></td>
                        <td>{a.detail}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>
          </>
        )}
      </main>
    </div>
  );
}
