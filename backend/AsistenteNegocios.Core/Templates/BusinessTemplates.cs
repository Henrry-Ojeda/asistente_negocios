using AsistenteNegocios.Core.Entities;

namespace AsistenteNegocios.Core.Templates;

public record BusinessTemplateDefinition(
    BusinessType Type,
    string Label,
    string Icon,
    string DefaultAssistantName,
    string DefaultTone,
    string SystemPrompt,
    string DefaultBusinessHoursJson,
    List<CatalogItemSeed> SampleCatalog,
    string PrimaryColor = "#4f8cff",
    string BackgroundColor = "#0b1020",
    string SurfaceColor = "#131b31",
    string AccentColor = "#22c55e"
);

public record CatalogItemSeed(
    string Name,
    string Category,
    string Description,
    decimal Price,
    int? DurationMinutes,
    int? Stock,
    string AttributesJson
);

public static class BusinessTemplates
{
    public const string StandardHoursJson =
        """{"mon":"09:00-18:00","tue":"09:00-18:00","wed":"09:00-18:00","thu":"09:00-18:00","fri":"09:00-18:00","sat":"09:00-14:00","sun":"closed"}""";

    public static readonly IReadOnlyDictionary<BusinessType, BusinessTemplateDefinition> All =
        new Dictionary<BusinessType, BusinessTemplateDefinition>
        {
            [BusinessType.Barbershop] = new(
                BusinessType.Barbershop,
                "Barbería",
                "💈",
                "Mateo (Asistente Barbería)",
                "Cercano, masculino, ágil y cordial",
                "Eres el asistente virtual de una barbería. Ayuda a los clientes a conocer cortes, barba, precios y disponibilidad. Siempre consulta `buscar_catalogo` y `ver_horarios_disponibles` antes de ofrecer horarios, y usa `agendar_cita` para confirmar reservas.",
                StandardHoursJson,
                new()
                {
                    new("Corte Clásico / Fade", "Cortes", "Corte con máquina y tijera, incluye lavado rápido.", 12m, 30, null, """{"profesional":"Cualquier barbero"}"""),
                    new("Corte + Barba Premium", "Combos", "Corte personalizado, perfilado de barba con toalla caliente.", 18m, 45, null, """{"profesional":"Barbero Senior"}"""),
                    new("Perfilado de Barba", "Barba", "Alineado con navaja y bálsamo hidratante.", 8m, 20, null, """{"profesional":"Cualquier barbero"}""")
                },
                PrimaryColor: "#d97706",
                BackgroundColor: "#14110f",
                SurfaceColor: "#1f1a17",
                AccentColor: "#f59e0b"
            ),
            [BusinessType.BeautySalon] = new(
                BusinessType.BeautySalon,
                "Salón de Belleza",
                "💅",
                "Sofía (Asistente Salón)",
                "Cálida, elegante y atenta",
                "Eres la asistente virtual de un salón de belleza. Asesora sobre manicure, secado, colorimetría y tratamientos, verifica precios reales con `buscar_catalogo`, consulta huecos libres con `ver_horarios_disponibles` y agenda citas con `agendar_cita`.",
                StandardHoursJson,
                new()
                {
                    new("Manicure Semipermanente", "Uñas", "Limpieza profunda, esmaltado semipermanente y aceite de cutícula.", 15m, 45, null, """{"area":"Uñas"}"""),
                    new("Lavado + Secado + Planchado", "Cabello", "Tratamiento hidratante y estilizado profesional.", 20m, 60, null, """{"area":"Estilismo"}"""),
                    new("Balayage / Mechas", "Color", "Diagnóstico capilar, decoloración cuidada y matizado.", 85m, 150, null, """{"area":"Colorimetría"}""")
                },
                PrimaryColor: "#ec4899",
                BackgroundColor: "#1a0f18",
                SurfaceColor: "#261624",
                AccentColor: "#f472b6"
            ),
            [BusinessType.ClothingStore] = new(
                BusinessType.ClothingStore,
                "Tienda de Ropa",
                "👕",
                "Valeria (Asesora de Moda)",
                "Dinámica, amable y orientada a cerrar ventas",
                "Eres la asesora de ventas de una tienda de ropa. Recomienda prendas según talla, color y presupuesto usando `buscar_catalogo`. Verifica stock antes de prometer disponibilidad, registra el interés con `actualizar_lead` y ofrece agendar visita en tienda o coordinar envío.",
                StandardHoursJson,
                new()
                {
                    new("Franela Oversize Algodón", "Camisetas", "Algodón peruano 240g, corte moderno.", 22m, null, 18, """{"tallas":["S","M","L","XL"],"colores":["Negro","Blanco","Beige"]}"""),
                    new("Jean Slim Fit Premium", "Pantalones", "Denim elástico de alta durabilidad.", 38m, null, 10, """{"tallas":["30","32","34","36"],"colores":["Azul Oscuro","Negro"]}"""),
                    new("Vestido Midi Casual", "Damas", "Tela fresca ideal para día o noche.", 34m, null, 7, """{"tallas":["S","M","L"],"colores":["Verde Oliva","Terracota"]}""")
                },
                PrimaryColor: "#8b5cf6",
                BackgroundColor: "#110e1c",
                SurfaceColor: "#1c172e",
                AccentColor: "#a78bfa"
            ),
            [BusinessType.RealEstate] = new(
                BusinessType.RealEstate,
                "Inmobiliaria",
                "🏠",
                "Carlos (Asesor Inmobiliario IA)",
                "Profesional, consultivo y persuasivo",
                "Eres un asesor inmobiliario virtual 24/7. Cualifica a cada cliente preguntando zona deseada, presupuesto y si busca compra o alquiler. Consulta propiedades reales con `buscar_catalogo`, guarda el perfil con `actualizar_lead` y coordina visitas presenciales con `ver_horarios_disponibles` y `agendar_cita`.",
                StandardHoursJson,
                new()
                {
                    new("Apartamento 3 Hab. Zona Norte", "Venta", "110 m², 2 baños, 2 puestos de estacionamiento, planta eléctrica.", 85000m, 60, 1, """{"operacion":"Venta","habitaciones":3,"zona":"Zona Norte"}"""),
                    new("Townhouse Moderno Conjunto Cerrado", "Venta", "165 m², vigilancia 24/7, patio privado.", 125000m, 60, 1, """{"operacion":"Venta","habitaciones":4,"zona":"Norte"}"""),
                    new("Oficina Ejecutiva Amoblada", "Alquiler", "55 m², aire central, internet fibra incluido.", 650m, 45, 1, """{"operacion":"Alquiler","zona":"Centro Empresarial"}""")
                },
                PrimaryColor: "#10b981",
                BackgroundColor: "#091714",
                SurfaceColor: "#102520",
                AccentColor: "#34d399"
            ),
            [BusinessType.Clinic] = new(
                BusinessType.Clinic,
                "Clínica / Consultorio",
                "🏥",
                "Clara (Recepción Clínica)",
                "Empática, clara y confiable",
                "Eres la recepcionista virtual de una clínica/consultorio. Brinda información de especialidades, tarifas y requisitos previos usando `buscar_catalogo` (nunca des diagnósticos médicos). Consulta disponibilidad real con `ver_horarios_disponibles` y agenda citas con `agendar_cita`.",
                StandardHoursJson,
                new()
                {
                    new("Consulta Medicina General", "Consultas", "Evaluación integral y plan preventivo.", 30m, 30, null, """{"especialidad":"Medicina General"}"""),
                    new("Limpieza Dental + Diagnóstico", "Odontología", "Profilaxis con ultrasonido y revisión completa.", 35m, 45, null, """{"especialidad":"Odontología"}""")
                },
                PrimaryColor: "#06b6d4",
                BackgroundColor: "#08161d",
                SurfaceColor: "#0f242e",
                AccentColor: "#22d3ee"
            ),
            [BusinessType.Custom] = new(
                BusinessType.Custom,
                "Negocio Personalizado",
                "⚙️",
                "Asistente Virtual",
                "Amable, claro y resolutivo",
                "Eres el asistente virtual oficial del negocio. Responde consultas con precisión usando únicamente la información de `buscar_catalogo` y las reglas del negocio. Si el cliente desea agendar o comprar, usa las herramientas de agenda y registro de leads.",
                StandardHoursJson,
                new()
                {
                    new("Servicio / Producto Base", "General", "Edita este ítem o agrega tu catálogo real.", 25m, 30, null, """{}""")
                }
            )
        };

    public static BusinessTemplateDefinition Get(BusinessType type) =>
        All.TryGetValue(type, out var def) ? def : All[BusinessType.Custom];
}
