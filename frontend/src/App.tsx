import { useCallback, useEffect, useMemo, useState } from 'react';
import * as signalR from '@microsoft/signalr';
import {
  ArrowLeft,
  BarChart3,
  Bot,
  Building2,
  Calendar,
  Clock,
  Download,
  Edit3,
  Image as ImageIcon,
  LayoutDashboard,
  LogOut,
  MessageSquare,
  Package,
  Palette,
  PlusCircle,
  Power,
  QrCode,
  Send,
  Settings,
  ShieldCheck,
  Sparkles,
  Trash2,
  Upload,
  UserCheck,
} from 'lucide-react';
import {
  apiFetch,
  uploadImage,
  type AdminTenantItem,
  type AiConfigData,
  type AppointmentItem,
  type AuditLogItem,
  type AuthUser,
  type CatalogItem,
  type ChatMessage,
  type ContactItem,
  type DashboardStats,
  type ReportData,
  type TemplateOption,
  type TenantInfo,
} from './api';

type ClientTabKey = 'dashboard' | 'reports' | 'catalog' | 'inbox' | 'appointments' | 'config';
type AdminTabKey = 'tenants' | 'create';
type ConfigSubTab = 'hours' | 'ai' | 'whatsapp' | 'brand';

const DAYS_LIST: { key: string; label: string }[] = [
  { key: 'mon', label: 'Lunes' },
  { key: 'tue', label: 'Martes' },
  { key: 'wed', label: 'Miércoles' },
  { key: 'thu', label: 'Jueves' },
  { key: 'fri', label: 'Viernes' },
  { key: 'sat', label: 'Sábado' },
  { key: 'sun', label: 'Domingo' },
];

type DaySchedule = { open: boolean; start: string; end: string };
type WeekSchedule = Record<string, DaySchedule>;

function parseHoursJson(raw?: string): WeekSchedule {
  const out: WeekSchedule = {};
  let parsed: Record<string, string> = {};
  try {
    if (raw) parsed = JSON.parse(raw);
  } catch { /* ignore */ }
  for (const d of DAYS_LIST) {
    const val = (parsed[d.key] || '').trim();
    if (!val || val.toLowerCase() === 'closed') {
      out[d.key] = { open: false, start: '09:00', end: '18:00' };
    } else {
      const [s, e] = val.split('-').map((x) => x.trim());
      out[d.key] = { open: true, start: s || '09:00', end: e || '18:00' };
    }
  }
  return out;
}

function serializeHoursJson(week: WeekSchedule): string {
  const obj: Record<string, string> = {};
  for (const d of DAYS_LIST) {
    const day = week[d.key];
    obj[d.key] = day?.open ? `${day.start || '09:00'}-${day.end || '18:00'}` : 'closed';
  }
  return JSON.stringify(obj);
}

const TONE_PRESETS = [
  'Cercano, amigable y servicial',
  'Profesional, elegante y consultivo',
  'Dinámico, juvenil y orientado a ventas',
  'Cálido, empático y claro',
];

const PALETTE_PRESETS = [
  { name: '💈 Barbería Dorada', primary: '#d97706', bg: '#14110f', surface: '#1f1a17', accent: '#f59e0b' },
  { name: '💅 Salón Rosa', primary: '#ec4899', bg: '#1a0f18', surface: '#261624', accent: '#f472b6' },
  { name: '👕 Moda Violeta', primary: '#8b5cf6', bg: '#110e1c', surface: '#1c172e', accent: '#a78bfa' },
  { name: '🏠 Inmobiliaria Esmeralda', primary: '#10b981', bg: '#091714', surface: '#102520', accent: '#34d399' },
  { name: '🏥 Clínica Cian', primary: '#06b6d4', bg: '#08161d', surface: '#0f242e', accent: '#22d3ee' },
  { name: '🚀 Azul Tech', primary: '#4f8cff', bg: '#0b1020', surface: '#131b31', accent: '#22c55e' },
];

const DEFAULT_PALETTE = { primary: '#4f8cff', bg: '#0b1020', surface: '#131b31', accent: '#22c55e' };

function applyPalette(primary?: string, bg?: string, surface?: string, accent?: string) {
  const root = document.documentElement.style;
  root.setProperty('--primary', primary || DEFAULT_PALETTE.primary);
  root.setProperty('--primary-hover', primary || DEFAULT_PALETTE.primary);
  root.setProperty('--bg', bg || DEFAULT_PALETTE.bg);
  root.setProperty('--surface', surface || DEFAULT_PALETTE.surface);
  root.setProperty('--success', accent || DEFAULT_PALETTE.accent);
}

export function App() {
  const [token, setToken] = useState<string | null>(() => localStorage.getItem('an_token'));
  const [user, setUser] = useState<AuthUser | null>(null);
  const [tenant, setTenant] = useState<TenantInfo | null>(null);
  const [impersonatedTenantId, setImpersonatedTenantId] = useState<string | null>(null);

  const [clientTab, setClientTab] = useState<ClientTabKey>('dashboard');
  const [adminTab, setAdminTab] = useState<AdminTabKey>('tenants');
  const [configSubTab, setConfigSubTab] = useState<ConfigSubTab>('hours');
  const [uploadingPhoto, setUploadingPhoto] = useState(false);
  const [notice, setNotice] = useState<string>('');
  const [error, setError] = useState<string>('');

  // Login state (solo login en pantalla pública)
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');

  // SaaS Manager state
  const [templates, setTemplates] = useState<TemplateOption[]>([]);
  const [adminTenants, setAdminTenants] = useState<AdminTenantItem[]>([]);
  const [newBizName, setNewBizName] = useState('');
  const [newBizType, setNewBizType] = useState<number>(0);
  const [newOwnerName, setNewOwnerName] = useState('');
  const [newOwnerEmail, setNewOwnerEmail] = useState('');
  const [newOwnerPass, setNewOwnerPass] = useState('');
  const [newBotPhone, setNewBotPhone] = useState('');
  const [newBizGeminiKey, setNewBizGeminiKey] = useState('');

  // Client portal data
  const [stats, setStats] = useState<DashboardStats | null>(null);
  const [reportDays, setReportDays] = useState<number>(30);
  const [reports, setReports] = useState<ReportData | null>(null);
  const [catalog, setCatalog] = useState<CatalogItem[]>([]);
  const [catalogFilter, setCatalogFilter] = useState<string>('Todas');
  const [catalogSearch, setCatalogSearch] = useState<string>('');
  const [editingItemId, setEditingItemId] = useState<string | null>(null);
  const [editItemDraft, setEditItemDraft] = useState({ name: '', category: '', description: '', price: '', currency: 'USD', durationMinutes: '', stock: '', imageUrl: '', isActive: true });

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
  const [newItem, setNewItem] = useState({ name: '', category: 'General', description: '', price: '20', currency: 'USD', durationMinutes: '30', stock: '', imageUrl: '', attributesJson: '{}' });

  const isSuperAdmin = user?.role === 'SuperAdmin';
  const activeTenantHeader = isSuperAdmin ? impersonatedTenantId : null;
  const inClientPortal = Boolean((tenant && !isSuperAdmin) || (isSuperAdmin && impersonatedTenantId));

  useEffect(() => {
    apiFetch<TemplateOption[]>('/api/auth/templates').then(setTemplates).catch(() => {});
  }, []);

  const loadTenantPortalData = useCallback(async (jwt: string, tenantHdr: string | null, days: number) => {
    const [d, rep, cat, cts, appts, cfg, audits] = await Promise.all([
      apiFetch<DashboardStats>('/api/dashboard', {}, jwt, tenantHdr),
      apiFetch<ReportData>(`/api/reports?days=${days}`, {}, jwt, tenantHdr),
      apiFetch<CatalogItem[]>('/api/catalog', {}, jwt, tenantHdr),
      apiFetch<ContactItem[]>('/api/contacts', {}, jwt, tenantHdr),
      apiFetch<AppointmentItem[]>('/api/appointments', {}, jwt, tenantHdr),
      apiFetch<AiConfigData>('/api/ai-config', {}, jwt, tenantHdr),
      apiFetch<AuditLogItem[]>('/api/security/audit', {}, jwt, tenantHdr).catch(() => []),
    ]);
    setStats(d);
    setReports(rep);
    setCatalog(cat);
    setContacts(cts);
    setAppointments(appts);
    setAiConfig(cfg);
    setAuditLogs(audits);
  }, []);

  const loadSession = useCallback(async (jwt: string, tenantHdr: string | null, days: number) => {
    try {
      const me = await apiFetch<{ user: AuthUser; tenant: TenantInfo | null }>('/api/auth/me', {}, jwt);
      setUser(me.user);
      setTenant(me.tenant);

      if (me.user.role === 'SuperAdmin') {
        const allTenants = await apiFetch<AdminTenantItem[]>('/api/admin/tenants', {}, jwt);
        setAdminTenants(allTenants);
        if (tenantHdr) {
          await loadTenantPortalData(jwt, tenantHdr, days);
        } else {
          setAiConfig(null);
          applyPalette();
        }
      } else if (me.tenant) {
        await loadTenantPortalData(jwt, null, days);
      }
    } catch {
      localStorage.removeItem('an_token');
      setToken(null);
      setUser(null);
      setTenant(null);
    }
  }, [loadTenantPortalData]);

  useEffect(() => {
    if (token) loadSession(token, activeTenantHeader, reportDays);
  }, [token, activeTenantHeader, reportDays, loadSession]);

  useEffect(() => {
    if (inClientPortal && aiConfig) {
      applyPalette(aiConfig.primaryColor, aiConfig.backgroundColor, aiConfig.surfaceColor, aiConfig.accentColor);
    } else if (inClientPortal && tenant) {
      applyPalette(tenant.primaryColor, tenant.backgroundColor, tenant.surfaceColor, tenant.accentColor);
    } else {
      applyPalette();
    }
  }, [inClientPortal, aiConfig, tenant]);

  // SignalR conexión en tiempo real cuando está dentro del portal del cliente
  useEffect(() => {
    if (!token || !inClientPortal) return;
    const conn = new signalR.HubConnectionBuilder()
      .withUrl(`/hubs/inbox?access_token=${encodeURIComponent(token)}`)
      .withAutomaticReconnect()
      .build();

    conn.on('NewMessage', (msg: ChatMessage) => {
      if (msg.contactId === selectedContactId) {
        setMessages((prev) => [...prev, msg]);
      }
      loadTenantPortalData(token, activeTenantHeader, reportDays).catch(() => {});
    });

    conn.start().then(() => {
      if (activeTenantHeader) conn.invoke('JoinTenant', activeTenantHeader).catch(() => {});
    }).catch(() => {});

    return () => {
      conn.stop().catch(() => {});
    };
  }, [token, inClientPortal, activeTenantHeader, selectedContactId, reportDays, loadTenantPortalData]);

  const handleLogin = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    try {
      const res = await apiFetch<{ token: string }>('/api/auth/login', {
        method: 'POST',
        body: JSON.stringify({ email, password }),
      });
      localStorage.setItem('an_token', res.token);
      setImpersonatedTenantId(null);
      setToken(res.token);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Correo o contraseña incorrectos');
    }
  };

  const logout = () => {
    localStorage.removeItem('an_token');
    setToken(null);
    setUser(null);
    setTenant(null);
    setImpersonatedTenantId(null);
    setAiConfig(null);
    applyPalette();
  };

  // --- SAAS MANAGER ACTIONS ---
  const handleAdminCreateBusiness = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!token) return;
    setError('');
    try {
      await apiFetch('/api/admin/tenants', {
        method: 'POST',
        body: JSON.stringify({
          businessName: newBizName,
          businessType: newBizType,
          ownerName: newOwnerName,
          ownerEmail: newOwnerEmail,
          ownerPassword: newOwnerPass,
          whatsAppAutomationPhone: newBotPhone,
          geminiApiKey: newBizGeminiKey,
        }),
      }, token);
      setNotice(`Empresa "${newBizName}" creada con éxito. El cliente ya puede iniciar sesión con ${newOwnerEmail}.`);
      setNewBizName('');
      setNewOwnerName('');
      setNewOwnerEmail('');
      setNewOwnerPass('');
      setNewBotPhone('');
      setNewBizGeminiKey('');
      setAdminTab('tenants');
      loadSession(token, null, reportDays);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Error creando empresa');
    }
  };

  const handleToggleTenantActive = async (id: string) => {
    if (!token) return;
    await apiFetch(`/api/admin/tenants/${id}/toggle`, { method: 'PATCH' }, token);
    loadSession(token, null, reportDays);
  };

  // --- CLIENT PORTAL ACTIONS ---
  const selectContact = async (contactId: string) => {
    setSelectedContactId(contactId);
    if (!token) return;
    const msgs = await apiFetch<ChatMessage[]>(`/api/contacts/${contactId}/messages`, {}, token, activeTenantHeader);
    setMessages(msgs);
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
        currency: newItem.currency || 'USD',
        durationMinutes: newItem.durationMinutes ? Number(newItem.durationMinutes) : null,
        stock: newItem.stock ? Number(newItem.stock) : null,
        imageUrl: newItem.imageUrl || '',
        attributesJson: newItem.attributesJson || '{}',
        isActive: true,
      }),
    }, token, activeTenantHeader);
    setNewItem({ name: '', category: 'General', description: '', price: '20', currency: 'USD', durationMinutes: '30', stock: '', imageUrl: '', attributesJson: '{}' });
    setNotice('Ítem agregado a la lista de precios.');
    loadTenantPortalData(token, activeTenantHeader, reportDays);
  };

  const handleUploadFile = async (file: File | undefined, onUploaded: (url: string) => void) => {
    if (!file || !token) return;
    setUploadingPhoto(true);
    setError('');
    try {
      const res = await uploadImage(file, token, activeTenantHeader);
      onUploaded(res.url);
      setNotice('Foto subida correctamente.');
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Error subiendo foto');
    } finally {
      setUploadingPhoto(false);
    }
  };

  const startEditCatalog = (item: CatalogItem) => {
    setEditingItemId(item.id);
    setEditItemDraft({
      name: item.name,
      category: item.category,
      description: item.description,
      price: String(item.price),
      currency: item.currency || 'USD',
      durationMinutes: item.durationMinutes != null ? String(item.durationMinutes) : '',
      stock: item.stock != null ? String(item.stock) : '',
      imageUrl: item.imageUrl || '',
      isActive: item.isActive,
    });
  };

  const saveEditCatalog = async (id: string) => {
    if (!token) return;
    await apiFetch(`/api/catalog/${id}`, {
      method: 'PUT',
      body: JSON.stringify({
        name: editItemDraft.name,
        category: editItemDraft.category,
        description: editItemDraft.description,
        price: Number(editItemDraft.price) || 0,
        currency: editItemDraft.currency || 'USD',
        durationMinutes: editItemDraft.durationMinutes ? Number(editItemDraft.durationMinutes) : null,
        stock: editItemDraft.stock ? Number(editItemDraft.stock) : null,
        imageUrl: editItemDraft.imageUrl || '',
        attributesJson: '{}',
        isActive: editItemDraft.isActive,
      }),
    }, token, activeTenantHeader);
    setEditingItemId(null);
    setNotice('Precio / ítem actualizado.');
    loadTenantPortalData(token, activeTenantHeader, reportDays);
  };

  const handleDeleteCatalog = async (id: string) => {
    if (!token) return;
    await apiFetch(`/api/catalog/${id}`, { method: 'DELETE' }, token, activeTenantHeader);
    loadTenantPortalData(token, activeTenantHeader, reportDays);
  };

  const handleSendHuman = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!token || !selectedContactId || !replyText.trim()) return;
    await apiFetch(`/api/contacts/${selectedContactId}/messages`, {
      method: 'POST',
      body: JSON.stringify({ text: replyText }),
    }, token, activeTenantHeader);
    setReplyText('');
    await selectContact(selectedContactId);
    loadTenantPortalData(token, activeTenantHeader, reportDays);
  };

  const toggleBotPause = async (c: ContactItem) => {
    if (!token) return;
    await apiFetch(`/api/contacts/${c.id}`, {
      method: 'PATCH',
      body: JSON.stringify({ botPaused: !c.botPaused }),
    }, token, activeTenantHeader);
    loadTenantPortalData(token, activeTenantHeader, reportDays);
  };

  const handleUpdateStage = async (c: ContactItem, stage: string) => {
    if (!token) return;
    await apiFetch(`/api/contacts/${c.id}`, {
      method: 'PATCH',
      body: JSON.stringify({ stage }),
    }, token, activeTenantHeader);
    loadTenantPortalData(token, activeTenantHeader, reportDays);
  };

  const handleEraseContact = async (c: ContactItem) => {
    if (!token) return;
    if (!window.confirm(`¿Borrar definitivamente a ${c.name}, su historial de mensajes y citas (Derecho al olvido)?`)) return;
    await apiFetch(`/api/contacts/${c.id}`, { method: 'DELETE' }, token, activeTenantHeader);
    setSelectedContactId(null);
    setMessages([]);
    setNotice(`Datos de ${c.name} eliminados permanentemente.`);
    loadTenantPortalData(token, activeTenantHeader, reportDays);
  };

  const handleSimulate = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!token || !simInput.trim()) return;
    setSimReply('Pensando...');
    try {
      const res = await apiFetch<{ reply: string }>('/api/chat/simulate', {
        method: 'POST',
        body: JSON.stringify({ message: simInput }),
      }, token, activeTenantHeader);
      setSimReply(res.reply);
      setSimInput('');
      loadTenantPortalData(token, activeTenantHeader, reportDays);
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
    }, token, activeTenantHeader);
    setNewGeminiKey('');
    setNotice(clearKey ? 'API Key propia eliminada.' : 'Configuración guardada correctamente.');
    loadTenantPortalData(token, activeTenantHeader, reportDays);
  };

  const handleConnectWhatsApp = async () => {
    if (!token) return;
    const res = await apiFetch<{ connected: boolean; state: string; qrBase64?: string | null; rawError?: string }>(
      '/api/whatsapp/connect',
      { method: 'POST' },
      token,
      activeTenantHeader,
    );
    setQrData(res);
    if (res.rawError) setError(res.rawError);
  };

  const handleApptStatus = async (id: string, status: number) => {
    if (!token) return;
    await apiFetch(`/api/appointments/${id}/status`, {
      method: 'PATCH',
      body: JSON.stringify({ status }),
    }, token, activeTenantHeader);
    loadTenantPortalData(token, activeTenantHeader, reportDays);
  };

  const exportReportCsv = () => {
    if (!reports) return;
    const rows = [
      ['Metrica', 'Valor'],
      ['Periodo (dias)', String(reports.days)],
      ['Total Leads/Clientes', String(reports.totalContacts)],
      ['Nuevos Leads en periodo', String(reports.newContactsPeriod)],
      ['Tasa de Conversion (%)', String(reports.conversionRate)],
      ['Citas Totales', String(reports.totalAppointments)],
      ['Citas Confirmadas', String(reports.confirmedAppointments)],
      ['Citas Completadas', String(reports.completedAppointments)],
      ['Citas Canceladas', String(reports.cancelledAppointments)],
      ['Ingresos Estimados (USD)', String(reports.estimatedRevenue)],
      ['Mensajes IA', String(reports.aiMessages)],
      ['Mensajes Humano', String(reports.humanMessages)],
    ];
    const csv = rows.map((r) => r.join(',')).join('\n');
    const blob = new Blob([csv], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `reporte-${aiConfig?.slug || 'negocio'}-${reports.days}d.csv`;
    a.click();
    URL.revokeObjectURL(url);
  };

  const categories = useMemo(() => ['Todas', ...Array.from(new Set(catalog.map((c) => c.category)))], [catalog]);
  const filteredCatalog = useMemo(() => {
    const q = catalogSearch.trim().toLowerCase();
    return catalog.filter((item) => {
      if (catalogFilter !== 'Todas' && item.category !== catalogFilter) return false;
      if (q && !`${item.name} ${item.description} ${item.category}`.toLowerCase().includes(q)) return false;
      return true;
    });
  }, [catalog, catalogFilter, catalogSearch]);

  // ===================== 1) PANTALLA DE LOGIN LIMPIA =====================
  if (!token) {
    return (
      <div className="auth-shell">
        <div className="auth-card" style={{ maxWidth: 420 }}>
          <div style={{ textAlign: 'center', marginBottom: 20 }}>
            <div style={{ fontSize: '2.2rem', marginBottom: 6 }}>🤖</div>
            <h1 className="brand-title">Asistente Negocios IA</h1>
            <p className="muted">Acceso al Sistema de Gestión y Asistente Comercial</p>
          </div>

          {error && <div className="alert error">{error}</div>}

          <form onSubmit={handleLogin}>
            <div className="field">
              <label>Correo electrónico</label>
              <input type="email" required value={email} onChange={(e) => setEmail(e.target.value)} placeholder="usuario@empresa.com" />
            </div>
            <div className="field">
              <label>Contraseña</label>
              <input type="password" required value={password} onChange={(e) => setPassword(e.target.value)} placeholder="••••••••" />
            </div>
            <button className="btn" style={{ width: '100%', marginTop: 6 }} type="submit">
              Iniciar Sesión
            </button>
          </form>

          <div className="muted" style={{ textAlign: 'center', fontSize: '0.78rem', marginTop: 18, borderTop: '1px solid var(--border)', paddingTop: 12 }}>
            Portal para <strong>Empresas Clientes</strong> y <strong>SaaS Manager</strong>.
          </div>
        </div>
      </div>
    );
  }

  // ===================== 2) SAAS MANAGER (SUPERADMIN) =====================
  if (isSuperAdmin && !impersonatedTenantId) {
    const totalLeads = adminTenants.reduce((acc, t) => acc + t.contactsCount, 0);
    const totalAppts = adminTenants.reduce((acc, t) => acc + t.appointmentsCount, 0);
    const activeCount = adminTenants.filter((t) => t.isActive).length;

    return (
      <div className="layout">
        <aside className="sidebar">
          <div style={{ padding: '6px 10px 14px', borderBottom: '1px solid var(--border)', marginBottom: 8 }}>
            <div style={{ fontWeight: 700, fontSize: '1.08rem' }}>🛡️ SaaS Manager</div>
            <div className="muted" style={{ fontSize: '0.78rem' }}>SuperAdmin · {user?.email}</div>
          </div>
          <button className={`nav-btn ${adminTab === 'tenants' ? 'active' : ''}`} onClick={() => setAdminTab('tenants')}>
            <Building2 size={18} /> Empresas Clientes
          </button>
          <button className={`nav-btn ${adminTab === 'create' ? 'active' : ''}`} onClick={() => setAdminTab('create')}>
            <PlusCircle size={18} /> Crear Asistente / Negocio
          </button>
          <div style={{ marginTop: 'auto' }}>
            <button className="nav-btn" style={{ width: '100%' }} onClick={logout}><LogOut size={18} /> Salir</button>
          </div>
        </aside>

        <main className="main">
          {notice && <div className="alert" onClick={() => setNotice('')}>{notice}</div>}
          {error && <div className="alert error" onClick={() => setError('')}>{error}</div>}

          {adminTab === 'tenants' && (
            <>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 16 }}>
                <h2 style={{ margin: 0 }}>SaaS Manager — Empresas Clientes</h2>
                <button className="btn" onClick={() => setAdminTab('create')}><PlusCircle size={16} /> Nuevo Negocio</button>
              </div>
              <div className="grid-4">
                <div className="card"><div className="muted">Empresas Registradas</div><div className="stat-val">{adminTenants.length}</div></div>
                <div className="card"><div className="muted">Empresas Activas</div><div className="stat-val">{activeCount}</div></div>
                <div className="card"><div className="muted">Leads Globales</div><div className="stat-val">{totalLeads}</div></div>
                <div className="card"><div className="muted">Citas Globales</div><div className="stat-val">{totalAppts}</div></div>
              </div>

              <div className="card">
                <table className="table">
                  <thead>
                    <tr>
                      <th>Empresa</th>
                      <th>Rubro</th>
                      <th>WhatsApp Bot</th>
                      <th>Gemini BYOK</th>
                      <th>Leads / Citas / Ítems</th>
                      <th>Estado</th>
                      <th>Acciones</th>
                    </tr>
                  </thead>
                  <tbody>
                    {adminTenants.length === 0 && (
                      <tr><td colSpan={7} className="muted">No hay empresas creadas aún. Haz clic en "Nuevo Negocio".</td></tr>
                    )}
                    {adminTenants.map((t) => (
                      <tr key={t.id}>
                        <td>
                          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                            <span style={{ width: 10, height: 10, borderRadius: '50%', background: t.primaryColor, display: 'inline-block' }} />
                            <strong>{t.name}</strong>
                          </div>
                          <div className="muted" style={{ fontSize: '0.78rem' }}>{t.slug}</div>
                        </td>
                        <td><span className="badge">{t.businessType}</span></td>
                        <td className="muted">{t.whatsAppAutomationPhone || t.evolutionInstanceName}</td>
                        <td><span className={`badge ${t.hasCustomGeminiKey ? 'ok' : ''}`}>{t.hasCustomGeminiKey ? 'Propia AES-256' : 'Global'}</span></td>
                        <td className="muted">{t.contactsCount} / {t.appointmentsCount} / {t.catalogCount}</td>
                        <td><span className={`badge ${t.isActive ? 'ok' : 'err'}`}>{t.isActive ? 'Activa' : 'Suspendida'}</span></td>
                        <td style={{ display: 'flex', gap: 6 }}>
                          <button className="btn sm" onClick={() => { setImpersonatedTenantId(t.id); setClientTab('dashboard'); }}>
                            Abrir Panel
                          </button>
                          <button className="btn secondary sm" title="Activar/Suspender" onClick={() => handleToggleTenantActive(t.id)}>
                            <Power size={14} />
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </>
          )}

          {adminTab === 'create' && (
            <div className="card" style={{ maxWidth: 680 }}>
              <h2 style={{ marginTop: 0 }}>Crear Asistente de Negocio (Alta de Cliente)</h2>
              <p className="muted">Elige el rubro para precargar catálogo, horarios, personalidad IA y paleta de colores base.</p>
              <form onSubmit={handleAdminCreateBusiness}>
                <div className="field">
                  <label>Rubro del negocio</label>
                  <div className="template-grid">
                    {templates.map((t) => (
                      <button
                        key={t.type}
                        type="button"
                        className={`template-btn ${newBizType === t.value ? 'selected' : ''}`}
                        onClick={() => setNewBizType(t.value)}
                      >
                        <div style={{ fontSize: '1.35rem' }}>{t.icon}</div>
                        <div>{t.label}</div>
                      </button>
                    ))}
                  </div>
                </div>
                <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12 }}>
                  <div className="field">
                    <label>Nombre de la empresa</label>
                    <input required value={newBizName} onChange={(e) => setNewBizName(e.target.value)} placeholder="Ej. Inmobiliaria Norte / Salón Glam" />
                  </div>
                  <div className="field">
                    <label>Nombre del dueño / responsable</label>
                    <input required value={newOwnerName} onChange={(e) => setNewOwnerName(e.target.value)} placeholder="Ej. Carlos Pérez" />
                  </div>
                  <div className="field">
                    <label>Número WhatsApp propio del Bot</label>
                    <input value={newBotPhone} onChange={(e) => setNewBotPhone(e.target.value)} placeholder="+584121234567" />
                  </div>
                  <div className="field">
                    <label>API Key de Gemini de esta empresa (opcional, AES-256)</label>
                    <input type="password" value={newBizGeminiKey} onChange={(e) => setNewBizGeminiKey(e.target.value)} placeholder="AIza..." />
                  </div>
                  <div className="field">
                    <label>Correo de acceso del cliente</label>
                    <input type="email" required value={newOwnerEmail} onChange={(e) => setNewOwnerEmail(e.target.value)} placeholder="cliente@empresa.com" />
                  </div>
                  <div className="field">
                    <label>Contraseña inicial del cliente</label>
                    <input type="password" required value={newOwnerPass} onChange={(e) => setNewOwnerPass(e.target.value)} placeholder="••••••••" />
                  </div>
                </div>
                <div style={{ display: 'flex', gap: 10, marginTop: 10 }}>
                  <button className="btn" type="submit">Crear Empresa y Asistente</button>
                  <button className="btn secondary" type="button" onClick={() => setAdminTab('tenants')}>Cancelar</button>
                </div>
              </form>
            </div>
          )}
        </main>
      </div>
    );
  }

  // ===================== 3) PORTAL DEL CLIENTE (SISTEMA DE GESTIÓN) =====================
  const activeContact = contacts.find((c) => c.id === selectedContactId) || null;
  const brandTitle = aiConfig?.name || tenant?.name || 'Mi Negocio';

  return (
    <div className="layout">
      <aside className="sidebar">
        <div style={{ padding: '6px 10px 14px', borderBottom: '1px solid var(--border)', marginBottom: 8 }}>
          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            {aiConfig?.logoUrl ? (
              <img src={aiConfig.logoUrl} alt="Logo" style={{ width: 28, height: 28, borderRadius: 6, objectFit: 'cover' }} />
            ) : (
              <span style={{ fontSize: '1.25rem' }}>🤖</span>
            )}
            <div style={{ fontWeight: 700, fontSize: '1.02rem' }}>{brandTitle}</div>
          </div>
          <div className="muted" style={{ fontSize: '0.78rem', marginTop: 4 }}>{aiConfig?.businessType || tenant?.businessType} · {user?.email}</div>
        </div>

        {isSuperAdmin && impersonatedTenantId && (
          <button
            className="btn secondary sm"
            style={{ marginBottom: 10 }}
            onClick={() => { setImpersonatedTenantId(null); setSelectedContactId(null); }}
          >
            <ArrowLeft size={14} /> Volver a SaaS Manager
          </button>
        )}

        <button className={`nav-btn ${clientTab === 'dashboard' ? 'active' : ''}`} onClick={() => setClientTab('dashboard')}><LayoutDashboard size={18} /> Dashboard</button>
        <button className={`nav-btn ${clientTab === 'reports' ? 'active' : ''}`} onClick={() => setClientTab('reports')}><BarChart3 size={18} /> Reportes</button>
        <button className={`nav-btn ${clientTab === 'catalog' ? 'active' : ''}`} onClick={() => setClientTab('catalog')}><Package size={18} /> Precios y Listas</button>
        <button className={`nav-btn ${clientTab === 'inbox' ? 'active' : ''}`} onClick={() => setClientTab('inbox')}><MessageSquare size={18} /> Chats & CRM</button>
        <button className={`nav-btn ${clientTab === 'appointments' ? 'active' : ''}`} onClick={() => setClientTab('appointments')}><Calendar size={18} /> Agenda / Citas</button>
        <button className={`nav-btn ${clientTab === 'config' ? 'active' : ''}`} onClick={() => setClientTab('config')}><Settings size={18} /> Configuración</button>

        <div style={{ marginTop: 'auto' }}>
          <button className="nav-btn" style={{ width: '100%' }} onClick={logout}><LogOut size={18} /> Salir</button>
        </div>
      </aside>

      <main className="main">
        {notice && <div className="alert" onClick={() => setNotice('')}>{notice}</div>}
        {error && <div className="alert error" onClick={() => setError('')}>{error}</div>}

        {/* DASHBOARD */}
        {clientTab === 'dashboard' && (
          <>
            <h2 style={{ marginTop: 0 }}>Dashboard — {brandTitle}</h2>
            <div className="grid-4">
              <div className="card"><div className="muted">Clientes / Leads</div><div className="stat-val">{stats?.totalContacts ?? 0}</div></div>
              <div className="card"><div className="muted">Citas Próximas</div><div className="stat-val">{stats?.upcomingAppts ?? 0}</div></div>
              <div className="card"><div className="muted">Ingresos Estimados ({reportDays}d)</div><div className="stat-val">${(reports?.estimatedRevenue ?? 0).toFixed(2)}</div></div>
              <div className="card"><div className="muted">Precios / Ítems Activos</div><div className="stat-val">{stats?.activeCatalog ?? 0}</div></div>
            </div>

            <div className="card">
              <h3 style={{ marginTop: 0, display: 'flex', alignItems: 'center', gap: 8 }}><Sparkles size={18} /> Simulador en vivo de tu Asistente IA</h3>
              <p className="muted">Prueba cómo responde tu asistente consultando tus listas de precios y disponibilidad real.</p>
              <form onSubmit={handleSimulate} style={{ display: 'flex', gap: 8 }}>
                <input
                  style={{ flex: 1, padding: '10px 12px', borderRadius: 10, border: '1px solid var(--border)', background: '#0d1428' }}
                  value={simInput}
                  onChange={(e) => setSimInput(e.target.value)}
                  placeholder="Ej: Hola, qué servicios tienen y qué horarios libres hay mañana?"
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

        {/* REPORTES Y ANALÍTICA */}
        {clientTab === 'reports' && reports && (
          <>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 10, marginBottom: 16 }}>
              <h2 style={{ margin: 0 }}>Reportes y Rendimiento</h2>
              <div style={{ display: 'flex', gap: 8 }}>
                {[7, 30, 90].map((d) => (
                  <button key={d} className={`btn sm ${reportDays === d ? '' : 'secondary'}`} onClick={() => setReportDays(d)}>
                    {d} días
                  </button>
                ))}
                <button className="btn success sm" onClick={exportReportCsv}><Download size={14} /> Exportar CSV</button>
              </div>
            </div>

            <div className="grid-4">
              <div className="card"><div className="muted">Ingresos Estimados</div><div className="stat-val">${reports.estimatedRevenue.toFixed(2)}</div></div>
              <div className="card"><div className="muted">Tasa de Conversión</div><div className="stat-val">{reports.conversionRate}%</div></div>
              <div className="card"><div className="muted">Citas ({reports.confirmedAppointments} conf. / {reports.completedAppointments} comp.)</div><div className="stat-val">{reports.totalAppointments}</div></div>
              <div className="card"><div className="muted">Atención IA vs Humano</div><div className="stat-val">{reports.aiMessages} / {reports.humanMessages}</div></div>
            </div>

            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(300px, 1fr))', gap: 16 }}>
              <div className="card">
                <h3 style={{ marginTop: 0 }}>Embudo de Clientes (CRM)</h3>
                {reports.stageCounts.length === 0 ? (
                  <div className="muted">Sin datos todavía.</div>
                ) : (
                  reports.stageCounts.map((s) => {
                    const pct = reports.totalContacts ? Math.round((s.count * 100) / reports.totalContacts) : 0;
                    return (
                      <div key={s.stage} style={{ marginBottom: 12 }}>
                        <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '0.88rem', marginBottom: 4 }}>
                          <span>{s.stage}</span>
                          <strong>{s.count} ({pct}%)</strong>
                        </div>
                        <div style={{ height: 8, borderRadius: 99, background: 'var(--surface-2)', overflow: 'hidden' }}>
                          <div style={{ width: `${pct}%`, height: '100%', background: 'var(--primary)' }} />
                        </div>
                      </div>
                    );
                  })
                )}
              </div>

              <div className="card">
                <h3 style={{ marginTop: 0 }}>Top Servicios / Productos Agendados</h3>
                {reports.topServices.length === 0 ? (
                  <div className="muted">Sin citas registradas en este periodo.</div>
                ) : (
                  <table className="table">
                    <thead><tr><th>Servicio</th><th>Citas</th><th>Estimado</th></tr></thead>
                    <tbody>
                      {reports.topServices.map((t) => (
                        <tr key={t.title}>
                          <td>{t.title}</td>
                          <td>{t.count}</td>
                          <td>${t.revenue.toFixed(2)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                )}
              </div>
            </div>
          </>
        )}

        {/* PRECIOS Y LISTAS */}
        {clientTab === 'catalog' && (
          <>
            <h2 style={{ marginTop: 0 }}>Precios, Listas y Galería de Fotos</h2>
            <div className="card">
              <h3 style={{ marginTop: 0 }}>Agregar servicio, producto o propiedad</h3>
              <form onSubmit={handleAddCatalog} style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: 10, alignItems: 'center' }}>
                <input required placeholder="Nombre (ej. Corte Fade / Apto 3 Hab)" value={newItem.name} onChange={(e) => setNewItem({ ...newItem, name: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                <input placeholder="Lista / Categoría" value={newItem.category} onChange={(e) => setNewItem({ ...newItem, category: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                <input type="number" step="0.01" placeholder="Precio" value={newItem.price} onChange={(e) => setNewItem({ ...newItem, price: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                <select value={newItem.currency} onChange={(e) => setNewItem({ ...newItem, currency: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }}>
                  <option value="USD">USD ($)</option>
                  <option value="VES">VES (Bs)</option>
                  <option value="EUR">EUR (€)</option>
                </select>
                <input type="number" placeholder="Duración (min)" value={newItem.durationMinutes} onChange={(e) => setNewItem({ ...newItem, durationMinutes: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                <input type="number" placeholder="Stock (opc.)" value={newItem.stock} onChange={(e) => setNewItem({ ...newItem, stock: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                <input placeholder="Descripción breve" value={newItem.description} onChange={(e) => setNewItem({ ...newItem, description: e.target.value })} style={{ padding: 10, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                <label className="btn secondary sm" style={{ cursor: 'pointer', height: 40 }}>
                  <Upload size={14} /> {uploadingPhoto ? 'Subiendo...' : newItem.imageUrl ? 'Foto lista ✓' : 'Subir Foto'}
                  <input type="file" accept="image/*" hidden onChange={(e) => handleUploadFile(e.target.files?.[0], (url) => setNewItem((prev) => ({ ...prev, imageUrl: url })))} />
                </label>
                <button className="btn" type="submit">+ Agregar</button>
              </form>
              {newItem.imageUrl && (
                <div style={{ marginTop: 10, display: 'flex', alignItems: 'center', gap: 10 }}>
                  <img src={newItem.imageUrl} alt="Vista previa" style={{ width: 54, height: 54, objectFit: 'cover', borderRadius: 10, border: '1px solid var(--border)' }} />
                  <span className="muted">Foto adjunta lista para guardar.</span>
                  <button type="button" className="btn danger sm" onClick={() => setNewItem({ ...newItem, imageUrl: '' })}>Quitar</button>
                </div>
              )}
            </div>

            <div className="card">
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 10, marginBottom: 12 }}>
                <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                  {categories.map((cat) => (
                    <button key={cat} className={`btn sm ${catalogFilter === cat ? '' : 'secondary'}`} onClick={() => setCatalogFilter(cat)}>
                      {cat}
                    </button>
                  ))}
                </div>
                <input
                  placeholder="Buscar por nombre o categoría..."
                  value={catalogSearch}
                  onChange={(e) => setCatalogSearch(e.target.value)}
                  style={{ padding: '8px 12px', borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428', minWidth: 220 }}
                />
              </div>

              <table className="table">
                <thead>
                  <tr><th>Foto</th><th>Nombre / Descripción</th><th>Lista</th><th>Precio</th><th>Duración / Stock</th><th>Estado</th><th>Acciones</th></tr>
                </thead>
                <tbody>
                  {filteredCatalog.map((item) => (
                    editingItemId === item.id ? (
                      <tr key={item.id}>
                        <td>
                          <label className="btn secondary sm" style={{ cursor: 'pointer' }}>
                            <Upload size={13} /> {editItemDraft.imageUrl ? 'Cambiar' : 'Foto'}
                            <input type="file" accept="image/*" hidden onChange={(e) => handleUploadFile(e.target.files?.[0], (url) => setEditItemDraft((prev) => ({ ...prev, imageUrl: url })))} />
                          </label>
                          {editItemDraft.imageUrl && (
                            <img src={editItemDraft.imageUrl} alt="" style={{ width: 42, height: 42, objectFit: 'cover', borderRadius: 8, display: 'block', marginTop: 4 }} />
                          )}
                        </td>
                        <td>
                          <input value={editItemDraft.name} onChange={(e) => setEditItemDraft({ ...editItemDraft, name: e.target.value })} style={{ width: '100%', padding: 6, borderRadius: 6, border: '1px solid var(--border)', background: '#0d1428', marginBottom: 4 }} />
                          <input value={editItemDraft.description} onChange={(e) => setEditItemDraft({ ...editItemDraft, description: e.target.value })} style={{ width: '100%', padding: 6, borderRadius: 6, border: '1px solid var(--border)', background: '#0d1428' }} />
                        </td>
                        <td><input value={editItemDraft.category} onChange={(e) => setEditItemDraft({ ...editItemDraft, category: e.target.value })} style={{ width: 100, padding: 6, borderRadius: 6, border: '1px solid var(--border)', background: '#0d1428' }} /></td>
                        <td>
                          <input type="number" step="0.01" value={editItemDraft.price} onChange={(e) => setEditItemDraft({ ...editItemDraft, price: e.target.value })} style={{ width: 80, padding: 6, borderRadius: 6, border: '1px solid var(--border)', background: '#0d1428' }} />
                        </td>
                        <td>
                          <input type="number" placeholder="min" value={editItemDraft.durationMinutes} onChange={(e) => setEditItemDraft({ ...editItemDraft, durationMinutes: e.target.value })} style={{ width: 65, padding: 6, borderRadius: 6, border: '1px solid var(--border)', background: '#0d1428', marginRight: 4 }} />
                          <input type="number" placeholder="stock" value={editItemDraft.stock} onChange={(e) => setEditItemDraft({ ...editItemDraft, stock: e.target.value })} style={{ width: 65, padding: 6, borderRadius: 6, border: '1px solid var(--border)', background: '#0d1428' }} />
                        </td>
                        <td>
                          <label style={{ fontSize: '0.8rem' }}>
                            <input type="checkbox" checked={editItemDraft.isActive} onChange={(e) => setEditItemDraft({ ...editItemDraft, isActive: e.target.checked })} /> Activo
                          </label>
                        </td>
                        <td style={{ display: 'flex', gap: 6 }}>
                          <button className="btn success sm" onClick={() => saveEditCatalog(item.id)}>Guardar</button>
                          <button className="btn secondary sm" onClick={() => setEditingItemId(null)}>Cancelar</button>
                        </td>
                      </tr>
                    ) : (
                      <tr key={item.id}>
                        <td>
                          {item.imageUrl ? (
                            <a href={item.imageUrl} target="_blank" rel="noreferrer">
                              <img src={item.imageUrl} alt={item.name} style={{ width: 48, height: 48, objectFit: 'cover', borderRadius: 10, border: '1px solid var(--border)' }} />
                            </a>
                          ) : (
                            <div style={{ width: 48, height: 48, borderRadius: 10, background: 'var(--surface-2)', display: 'grid', placeItems: 'center', color: 'var(--muted)' }}>
                              <ImageIcon size={18} />
                            </div>
                          )}
                        </td>
                        <td><strong>{item.name}</strong><div className="muted" style={{ fontSize: '0.8rem' }}>{item.description}</div></td>
                        <td><span className="badge">{item.category}</span></td>
                        <td><strong>{item.currency} {item.price}</strong></td>
                        <td className="muted">{item.durationMinutes ? `${item.durationMinutes} min` : '—'} / {item.stock ?? '∞'}</td>
                        <td><span className={`badge ${item.isActive ? 'ok' : 'err'}`}>{item.isActive ? 'Activo' : 'Inactivo'}</span></td>
                        <td style={{ display: 'flex', gap: 6 }}>
                          <button className="btn secondary sm" title="Editar precio o foto" onClick={() => startEditCatalog(item)}><Edit3 size={14} /></button>
                          <button className="btn danger sm" title="Eliminar" onClick={() => handleDeleteCatalog(item.id)}><Trash2 size={14} /></button>
                        </td>
                      </tr>
                    )
                  ))}
                </tbody>
              </table>
            </div>
          </>
        )}

        {/* CHATS & CRM */}
        {clientTab === 'inbox' && (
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
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', borderBottom: '1px solid var(--border)', paddingBottom: 10, flexWrap: 'wrap', gap: 8 }}>
                    <div>
                      <strong>{activeContact.name}</strong>{' '}
                      <select
                        value={activeContact.stage}
                        onChange={(e) => handleUpdateStage(activeContact, e.target.value)}
                        style={{ padding: '2px 8px', borderRadius: 99, border: '1px solid var(--border)', background: 'var(--surface-2)', fontSize: '0.78rem' }}
                      >
                        {['Nuevo', 'Cualificado', 'Cita Agendada', 'Cliente', 'Perdido'].map((st) => (
                          <option key={st} value={st}>{st}</option>
                        ))}
                      </select>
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

        {/* AGENDA / CITAS */}
        {clientTab === 'appointments' && (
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

        {/* CONFIGURACIÓN FÁCIL POR PESTAÑAS (CERO JSON + EDITOR VISUAL DE HORARIOS + SUBIDA DE LOGO) */}
        {clientTab === 'config' && aiConfig && (() => {
          const week = parseHoursJson(aiConfig.businessHoursJson);
          const updateDay = (key: string, patch: Partial<DaySchedule>) => {
            const next = { ...week, [key]: { ...week[key], ...patch } };
            setAiConfig({ ...aiConfig, businessHoursJson: serializeHoursJson(next) });
          };
          const copyMondayToWeekdays = () => {
            const mon = week.mon;
            const next = { ...week, tue: { ...mon }, wed: { ...mon }, thu: { ...mon }, fri: { ...mon } };
            setAiConfig({ ...aiConfig, businessHoursJson: serializeHoursJson(next) });
            setNotice('Horario de Lunes copiado a Lunes–Viernes.');
          };

          return (
          <>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 10, marginBottom: 14 }}>
              <h2 style={{ margin: 0 }}>Configuración de tu Negocio</h2>
              <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                <button type="button" className={`btn sm ${configSubTab === 'hours' ? '' : 'secondary'}`} onClick={() => setConfigSubTab('hours')}>
                  <Clock size={14} /> Horarios y Negocio
                </button>
                <button type="button" className={`btn sm ${configSubTab === 'ai' ? '' : 'secondary'}`} onClick={() => setConfigSubTab('ai')}>
                  <Bot size={14} /> Asistente IA
                </button>
                <button type="button" className={`btn sm ${configSubTab === 'whatsapp' ? '' : 'secondary'}`} onClick={() => setConfigSubTab('whatsapp')}>
                  <QrCode size={14} /> WhatsApp (QR)
                </button>
                <button type="button" className={`btn sm ${configSubTab === 'brand' ? '' : 'secondary'}`} onClick={() => setConfigSubTab('brand')}>
                  <Palette size={14} /> Marca y Privacidad
                </button>
              </div>
            </div>

            <form onSubmit={(e) => handleSaveConfig(e, false)}>
              {/* SUB-TAB 1: HORARIOS VISUALES Y DATOS DEL NEGOCIO */}
              {configSubTab === 'hours' && (
                <div className="card">
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 10, marginBottom: 14 }}>
                    <div>
                      <h3 style={{ margin: 0 }}>Horarios de Atención (Fácil por día)</h3>
                      <div className="muted">Activa los días abiertos y elige la hora de apertura y cierre. La IA respetará estos horarios al agendar citas.</div>
                    </div>
                    <button type="button" className="btn secondary sm" onClick={copyMondayToWeekdays}>
                      Copiar Lunes a Lun–Vie
                    </button>
                  </div>

                  <div style={{ display: 'grid', gap: 8, marginBottom: 18 }}>
                    {DAYS_LIST.map((d) => {
                      const day = week[d.key];
                      return (
                        <div
                          key={d.key}
                          style={{
                            display: 'grid',
                            gridTemplateColumns: '120px 110px 1fr 1fr',
                            alignItems: 'center',
                            gap: 10,
                            padding: '10px 12px',
                            borderRadius: 10,
                            background: 'var(--surface-2)',
                            border: '1px solid var(--border)',
                          }}
                        >
                          <strong>{d.label}</strong>
                          <label style={{ display: 'flex', alignItems: 'center', gap: 6, cursor: 'pointer', fontSize: '0.85rem' }}>
                            <input
                              type="checkbox"
                              checked={day.open}
                              onChange={(e) => updateDay(d.key, { open: e.target.checked })}
                            />
                            {day.open ? 'Abierto' : 'Cerrado'}
                          </label>
                          {day.open ? (
                            <>
                              <input type="time" value={day.start} onChange={(e) => updateDay(d.key, { start: e.target.value })} style={{ padding: 7, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                              <input type="time" value={day.end} onChange={(e) => updateDay(d.key, { end: e.target.value })} style={{ padding: 7, borderRadius: 8, border: '1px solid var(--border)', background: '#0d1428' }} />
                            </>
                          ) : (
                            <div className="muted" style={{ gridColumn: 'span 2', fontSize: '0.82rem' }}>No se aceptan citas este día</div>
                          )}
                        </div>
                      );
                    })}
                  </div>

                  <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))', gap: 12 }}>
                    <div className="field">
                      <label>Dirección del negocio</label>
                      <input value={aiConfig.address} onChange={(e) => setAiConfig({ ...aiConfig, address: e.target.value })} placeholder="Ej. Av. Bella Vista, Maracaibo" />
                    </div>
                    <div className="field">
                      <label>Recordatorio automático antes de la cita</label>
                      <select
                        value={aiConfig.reminderMinutesBefore}
                        onChange={(e) => setAiConfig({ ...aiConfig, reminderMinutesBefore: Number(e.target.value) })}
                      >
                        <option value={30}>30 minutos antes</option>
                        <option value={60}>1 hora antes</option>
                        <option value={120}>2 horas antes (Recomendado)</option>
                        <option value={1440}>24 horas antes</option>
                      </select>
                    </div>
                    <div className="field">
                      <label>Hora del resumen matutino al dueño</label>
                      <input type="time" value={aiConfig.morningSummaryHour || '08:00'} onChange={(e) => setAiConfig({ ...aiConfig, morningSummaryHour: e.target.value })} />
                    </div>
                  </div>
                </div>
              )}

              {/* SUB-TAB 2: ASISTENTE IA & GEMINI BYOK */}
              {configSubTab === 'ai' && (
                <div className="card">
                  <h3 style={{ marginTop: 0 }}>Personalidad del Asistente y Clave Gemini</h3>
                  <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12 }}>
                    <div className="field">
                      <label>Nombre del Asistente</label>
                      <input value={aiConfig.assistantName} onChange={(e) => setAiConfig({ ...aiConfig, assistantName: e.target.value })} />
                    </div>
                    <div className="field">
                      <label>Tono de atención</label>
                      <input value={aiConfig.tone} onChange={(e) => setAiConfig({ ...aiConfig, tone: e.target.value })} />
                    </div>
                  </div>
                  <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', marginBottom: 14 }}>
                    {TONE_PRESETS.map((t) => (
                      <button key={t} type="button" className="btn secondary sm" onClick={() => setAiConfig({ ...aiConfig, tone: t })}>
                        {t}
                      </button>
                    ))}
                  </div>
                  <div className="field">
                    <label>Instrucciones de cómo atender a tus clientes</label>
                    <textarea rows={4} value={aiConfig.systemPrompt} onChange={(e) => setAiConfig({ ...aiConfig, systemPrompt: e.target.value })} />
                  </div>
                  <div className="field">
                    <label>Mensaje fuera de horario</label>
                    <input value={aiConfig.outOfHoursMessage} onChange={(e) => setAiConfig({ ...aiConfig, outOfHoursMessage: e.target.value })} />
                  </div>
                  <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12, marginTop: 12, paddingTop: 12, borderTop: '1px solid var(--border)' }}>
                    <div className="field">
                      <label>
                        API Key de Gemini propia (cifrada AES-256){' '}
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
                      <label>Modelo Gemini</label>
                      <input value={aiConfig.geminiModel} onChange={(e) => setAiConfig({ ...aiConfig, geminiModel: e.target.value })} placeholder="gemini-3.5-flash-lite" />
                    </div>
                  </div>
                </div>
              )}

              {/* SUB-TAB 3: WHATSAPP PROPIO (QR) */}
              {configSubTab === 'whatsapp' && (
                <div className="card">
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 10, marginBottom: 14 }}>
                    <div>
                      <h3 style={{ margin: 0, display: 'flex', alignItems: 'center', gap: 8 }}>
                        <QrCode size={18} /> WhatsApp Dedicado ({aiConfig.whatsAppAutomationPhone || aiConfig.evolutionInstanceName})
                        {aiConfig.webhookProtected && <span className="badge ok">Webhook Cifrado</span>}
                      </h3>
                      <div className="muted">Conecta el número propio de tu negocio escaneando el QR de WhatsApp.</div>
                    </div>
                    <button type="button" className="btn" onClick={handleConnectWhatsApp}>Generar QR / Verificar Estado</button>
                  </div>

                  {qrData && (
                    <div style={{ marginBottom: 16 }}>
                      <span className={`badge ${qrData.connected ? 'ok' : 'warn'}`}>Estado: {qrData.state}</span>
                      {qrData.qrBase64 && (
                        <div style={{ marginTop: 12 }}>
                          <img src={qrData.qrBase64.startsWith('data:') ? qrData.qrBase64 : `data:image/png;base64,${qrData.qrBase64}`} alt="QR WhatsApp" style={{ width: 230, borderRadius: 12, background: '#fff', padding: 8 }} />
                        </div>
                      )}
                    </div>
                  )}

                  <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12 }}>
                    <div className="field">
                      <label>Número WhatsApp propio del Bot</label>
                      <input value={aiConfig.whatsAppAutomationPhone} onChange={(e) => setAiConfig({ ...aiConfig, whatsAppAutomationPhone: e.target.value })} placeholder="+584121234567" />
                    </div>
                    <div className="field">
                      <label>WhatsApp del Dueño (resumen matutino y alertas)</label>
                      <input value={aiConfig.ownerWhatsAppJid} onChange={(e) => setAiConfig({ ...aiConfig, ownerWhatsAppJid: e.target.value })} placeholder="584129876543" />
                    </div>
                  </div>
                </div>
              )}

              {/* SUB-TAB 4: MARCA, PALETA DE COLORES Y PRIVACIDAD */}
              {configSubTab === 'brand' && (
                <>
                  <div className="card">
                    <h3 style={{ marginTop: 0, display: 'flex', alignItems: 'center', gap: 8 }}><Palette size={18} /> Logo y Paleta de Colores de tu Empresa</h3>
                    <div style={{ display: 'flex', alignItems: 'center', gap: 14, flexWrap: 'wrap', marginBottom: 16, padding: 12, borderRadius: 12, background: 'var(--surface-2)' }}>
                      {aiConfig.logoUrl ? (
                        <img src={aiConfig.logoUrl} alt="Logo empresa" style={{ width: 56, height: 56, borderRadius: 12, objectFit: 'cover', border: '1px solid var(--border)' }} />
                      ) : (
                        <div style={{ width: 56, height: 56, borderRadius: 12, background: '#0d1428', display: 'grid', placeItems: 'center', fontSize: '1.5rem' }}>🤖</div>
                      )}
                      <div style={{ flex: 1 }}>
                        <strong>Logo de tu negocio</strong>
                        <div className="muted" style={{ fontSize: '0.8rem' }}>Sube tu logo desde tu PC o celular (JPG, PNG o WEBP).</div>
                      </div>
                      <label className="btn secondary sm" style={{ cursor: 'pointer' }}>
                        <Upload size={14} /> {uploadingPhoto ? 'Subiendo...' : 'Subir Logo'}
                        <input type="file" accept="image/*" hidden onChange={(e) => handleUploadFile(e.target.files?.[0], (url) => setAiConfig((prev) => prev ? { ...prev, logoUrl: url } : prev))} />
                      </label>
                    </div>

                    <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8, marginBottom: 14 }}>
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
                  </div>

                  <div className="card">
                    <h3 style={{ marginTop: 0, display: 'flex', alignItems: 'center', gap: 8 }}><ShieldCheck size={18} /> Privacidad y Auditoría</h3>
                    <div style={{ display: 'grid', gridTemplateColumns: '220px 1fr', gap: 12 }}>
                      <div className="field">
                        <label>Retención de chats (días)</label>
                        <input type="number" min={7} max={3650} value={aiConfig.dataRetentionDays} onChange={(e) => setAiConfig({ ...aiConfig, dataRetentionDays: Number(e.target.value) || 90 })} />
                      </div>
                      <div className="field">
                        <label>Aviso de Privacidad del negocio</label>
                        <input value={aiConfig.privacyNotice} onChange={(e) => setAiConfig({ ...aiConfig, privacyNotice: e.target.value })} />
                      </div>
                    </div>
                    {auditLogs.length > 0 && (
                      <table className="table" style={{ marginTop: 8 }}>
                        <thead><tr><th>Fecha</th><th>Acción</th><th>Detalle</th></tr></thead>
                        <tbody>
                          {auditLogs.slice(0, 8).map((a) => (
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

              {/* Barra fija de guardar */}
              <div className="card" style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 10 }}>
                <label style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer' }}>
                  <input type="checkbox" checked={aiConfig.isBotEnabled} onChange={(e) => setAiConfig({ ...aiConfig, isBotEnabled: e.target.checked })} />
                  Asistente IA activo automáticamente en WhatsApp
                </label>
                <div style={{ display: 'flex', gap: 8 }}>
                  {aiConfig.hasCustomGeminiKey && (
                    <button className="btn danger sm" type="button" onClick={(e) => handleSaveConfig(e, true)}>Quitar Key Propia</button>
                  )}
                  <button className="btn" type="submit">Guardar Cambios</button>
                </div>
              </div>
            </form>
          </>
          );
        })()}
      </main>
    </div>
  );
}
