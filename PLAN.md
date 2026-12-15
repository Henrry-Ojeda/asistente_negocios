# PLAN.md — Plataforma SaaS de Asistentes IA (`Asistente_Negocios`)

- **Ruta del proyecto:** `C:\Users\Usuario\source\repos\Asistente_Negocios`
- **Objetivo:** Plataforma **Multi-Tenant SaaS** para crear y vender asistentes comerciales de IA por WhatsApp adaptables a cualquier rubro (inmobiliaria, tienda de ropa, barbería, salón de belleza, clínica, etc.) desde un único backend y panel web.

## Arquitectura y Reglas Permanentes
- **Backend (`backend/`):** ASP.NET Core Web API (`.NET 9`) + EF Core 9 + **SQL Server** + SignalR (tiempo real para chats/citas) + JWT Auth + aislamiento Multi-Tenant por `TenantId` con EF Core Global Query Filters.
- **Frontend (`frontend/`):** React + TypeScript + Vite + Tailwind CSS.
- **WhatsApp:** Evolution API (1 instancia por negocio/tenant, QR directo en el panel, webhook `/api/webhooks/evolution/{tenantSlug}`).
- **IA Multimodal:** Gemini (`gemini-2.5-flash` configurable vía `GEMINI_MODEL`) con soporte nativo para texto, notas de voz e imágenes + Tool Calling real (catálogo, disponibilidad, agendar/cancelar citas, CRM de leads y escalación a humano).
- **Zona horaria por defecto:** `America/Caracas` (`UTC-4`, configurable por tenant).

## Estado Actual
- ✅ **MVP completo (Fases 1–5) construido y verificado localmente:**
  - **Backend `.NET 9`:** Solución limpia (`Core`, `Infrastructure`, `Api`, `Tests`), EF Core 9 + SQL Server con **Global Query Filters por `TenantId`**, JWT Auth, 6 plantillas de rubro en 1 clic (`Barbería`, `Salón de Belleza`, `Tienda de Ropa`, `Inmobiliaria`, `Clínica`, `Personalizado`), motor de disponibilidad de horarios, CRM de leads, **Evolution API** multi-instancia (QR + webhook texto/audio/imagen), motor **Gemini multimodal** con Tool Calling real (`buscar_catalogo`, `ver_horarios_disponibles`, `agendar_cita`, `actualizar_lead`, `solicitar_humano`), **SignalR** en vivo (`/hubs/inbox`) y `ReminderBackgroundService` (recordatorios + resumen matutino al dueño).
  - **Frontend React/TypeScript/Vite:**
    - **Pantalla de Login limpia** (sin registro público de empresas).
    - **Vista SaaS Manager (`SuperAdmin`):** Métricas globales, listado de empresas clientes, alta guiada de nuevos negocios/asistentes por rubro (con WhatsApp dedicado + Gemini Key BYOK), activar/suspender empresas e impersonación segura ("Abrir Panel" vía `X-Tenant-Id`).
    - **Portal del Cliente (Sistema de Gestión):** **Dashboard** con Simulador de Chat IA, **Reportes y Analítica** (ingresos estimados, conversión CRM, top servicios, IA vs Humano, exportación CSV), **Precios y Listas** (edición inline, filtros por categoría, búsqueda, monedas USD/VES/EUR, stock y activo/inactivo), **Chats & CRM** en vivo (SignalR + Takeover Humano + cambio de etapa + Derecho al olvido), **Agenda / Citas** y **Configuración** (WhatsApp QR, Gemini Key cifrada, **Paleta de Colores y Logo por empresa**, Privacidad y Auditoría).
  - **Seguridad, Privacidad y BYOK por Empresa:**
    - **API Key de Gemini propia por empresa** cifrada en reposo con **AES-256-GCM** (`SecretProtector`, nunca se devuelve en claro al frontend; solo hint enmascarado `AIza••••XXXX`) + modelo configurable.
    - **Número WhatsApp dedicado por empresa** (`WhatsAppAutomationPhone`) separado del número del dueño (`OwnerWhatsAppJid`), con instancia Evolution API aislada y **`WebhookSecret` único por empresa** validado en tiempo constante (`CryptographicOperations.FixedTimeEquals`).
    - **Hardening HTTP y Privacidad:** Cabeceras de seguridad (`nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, `Permissions-Policy`), **Rate Limiting** por IP en `/api/auth/*` (15/min) y `/api/webhooks/*` (120/min), purga automática de mensajes por `DataRetentionDays`, **Derecho al olvido** (`DELETE /api/contacts/{id}`), aviso de privacidad inyectado al asistente y **Registro de Auditoría** (`AuditLogs`).
  - **Pruebas y Docker:** `dotnet test` (3/3 tests en verde: aislamiento multi-tenant, disponibilidad de agenda y cifrado AES-256-GCM / webhook secrets), `Dockerfile` multi-stage y `docker-compose.yml` listo para VPS Contabo (`jarvis_net`).
- ⏳ **Pendiente:** Crear repositorio remoto en GitHub, configurar `.env` con `GEMINI_API_KEY`, `EVOLUTION_API_KEY` y `SQL_CONNECTION_STRING`, y desplegar en el VPS Contabo.

## Comandos Clave
- **Backend tests:** `dotnet test backend/AsistenteNegocios.sln`
- **Backend run:** `dotnet run --project backend/AsistenteNegocios.Api`
- **Frontend build:** `Set-Location frontend; npm run build`
- **Docker:** `docker compose up -d --build`
