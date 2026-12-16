export interface AuthUser {
  id: string;
  fullName: string;
  email: string;
  role: string;
  tenantId?: string | null;
}

export interface TenantInfo {
  id: string;
  name: string;
  slug: string;
  businessType: string;
  evolutionInstanceName: string;
  primaryColor?: string;
  backgroundColor?: string;
  surfaceColor?: string;
  accentColor?: string;
  logoUrl?: string;
}

export interface TemplateOption {
  type: string;
  value: number;
  label: string;
  icon: string;
  defaultAssistantName: string;
  defaultTone: string;
  sampleCount: number;
}

export interface DashboardStats {
  totalContacts: number;
  activeCatalog: number;
  todayMessages: number;
  aiMessages: number;
  upcomingAppts: number;
  pausedChats: number;
}

export interface CatalogItem {
  id: string;
  name: string;
  category: string;
  description: string;
  price: number;
  currency: string;
  durationMinutes?: number | null;
  stock?: number | null;
  imageUrl?: string;
  attributesJson: string;
  isActive: boolean;
}

export interface ContactItem {
  id: string;
  name: string;
  phone: string;
  whatsAppJid: string;
  stage: string;
  notes: string;
  botPaused: boolean;
  lastInteractionUtc: string;
  lastMessage: string;
}

export interface ChatMessage {
  id: string;
  contactId: string;
  sender: 'Customer' | 'Ai' | 'HumanAgent' | string;
  content: string;
  mediaType?: string;
  createdAtUtc: string;
}

export interface AppointmentItem {
  id: string;
  contactId: string;
  contactName: string;
  contactPhone: string;
  title: string;
  staffName: string;
  startUtc: string;
  endUtc: string;
  status: string;
  notes: string;
  reminderSent: boolean;
}

export interface AiConfigData {
  assistantName: string;
  tone: string;
  systemPrompt: string;
  businessHoursJson: string;
  outOfHoursMessage: string;
  faqsJson: string;
  isBotEnabled: boolean;
  morningSummaryHour: string;
  reminderMinutesBefore: number;
  hasCustomGeminiKey: boolean;
  geminiKeyHint: string;
  geminiModel: string;
  name: string;
  slug: string;
  businessType: string;
  phone: string;
  whatsAppAutomationPhone: string;
  ownerWhatsAppJid: string;
  address: string;
  timeZoneId: string;
  evolutionInstanceName: string;
  dataRetentionDays: number;
  privacyNotice: string;
  primaryColor: string;
  backgroundColor: string;
  surfaceColor: string;
  accentColor: string;
  logoUrl: string;
  webhookProtected: boolean;
}

export interface AuditLogItem {
  id: string;
  action: string;
  detail: string;
  createdAtUtc: string;
}

export interface AdminTenantItem {
  id: string;
  name: string;
  slug: string;
  businessType: string;
  plan: string;
  isActive: boolean;
  phone: string;
  whatsAppAutomationPhone: string;
  evolutionInstanceName: string;
  primaryColor: string;
  backgroundColor: string;
  surfaceColor: string;
  accentColor: string;
  hasCustomGeminiKey: boolean;
  contactsCount: number;
  appointmentsCount: number;
  catalogCount: number;
  createdAtUtc: string;
}

export interface ReportData {
  days: number;
  totalContacts: number;
  newContactsPeriod: number;
  conversionRate: number;
  totalAppointments: number;
  confirmedAppointments: number;
  completedAppointments: number;
  cancelledAppointments: number;
  estimatedRevenue: number;
  totalMessages: number;
  customerMessages: number;
  aiMessages: number;
  humanMessages: number;
  stageCounts: { stage: string; count: number }[];
  topServices: { title: string; count: number; revenue: number }[];
}

export async function apiFetch<T = unknown>(
  path: string,
  options: RequestInit = {},
  token?: string | null,
  activeTenantId?: string | null,
): Promise<T> {
  const headers: Record<string, string> = {
    'Content-Type': 'application/json',
    ...(options.headers as Record<string, string> | undefined),
  };
  if (token) headers.Authorization = `Bearer ${token}`;
  if (activeTenantId) headers['X-Tenant-Id'] = activeTenantId;

  const res = await fetch(path, { ...options, headers });
  if (!res.ok) {
    let msg = `Error HTTP ${res.status}`;
    try {
      const body = await res.json();
      if (body?.message) msg = body.message;
    } catch { /* ignore */ }
    throw new Error(msg);
  }
  return res.json() as Promise<T>;
}

export async function uploadImage(
  file: File,
  token?: string | null,
  activeTenantId?: string | null,
): Promise<{ url: string; fileName: string }> {
  const form = new FormData();
  form.append('file', file);
  const headers: Record<string, string> = {};
  if (token) headers.Authorization = `Bearer ${token}`;
  if (activeTenantId) headers['X-Tenant-Id'] = activeTenantId;

  const res = await fetch('/api/media/upload', { method: 'POST', headers, body: form });
  if (!res.ok) {
    let msg = `Error subiendo imagen (HTTP ${res.status})`;
    try {
      const body = await res.json();
      if (body?.message) msg = body.message;
    } catch { /* ignore */ }
    throw new Error(msg);
  }
  return res.json();
}
