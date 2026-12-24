using System;
using System.Linq;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Services
{
    // Deja cargado el tablero con lo que había en la planilla "TAREAS DE WAMANI"
    // del Drive (hoja DETALLADO), al 22/12/2026.
    //
    // Corre UNA SOLA VEZ: si ya hay alguna tarea cargada no toca nada, así que
    // nada de lo que se mueva a mano se vuelve a pisar en el próximo deploy.
    //
    // Las fechas de la planilla venían como "16/12" sin año: las de noviembre y
    // diciembre son 2026 y las de enero, 2027.
    public static class ObjetivosSeed
    {
        public static void Sembrar(AppDbContext db)
        {
            if (db.Tareas.Any()) return;

            var ahora = Reloj.AhoraJujuy();

            void T(string titulo, string area, string responsable, string? apoyo,
                   DateTime? limite, string estado = "Buzón", string? detalle = null)
            {
                db.Tareas.Add(new Tarea
                {
                    Titulo = titulo,
                    Area = area,
                    Responsable = responsable,
                    Apoyo = apoyo,
                    Estado = estado,
                    Limite = limite,
                    Detalle = detalle,
                    Mes = limite.HasValue ? new DateTime(limite.Value.Year, limite.Value.Month, 1) : null,
                    CreadaEl = ahora,
                    CreadaPor = "Planilla del Drive"
                });
            }

            static DateTime F(int dia, int mes, int anio) => new DateTime(anio, mes, dia);

            // ── Las que venían colgadas de noviembre, sin fecha de cierre ──────
            T("Creación video Inca Cueva", "Videos", "Lucho", null, null,
              detalle: "Venía de la planilla desde el 24/11/2026 sin fecha de fin. Hay que cerrarla o matarla.");
            T("Creación video La Sala", "Videos", "Lucho", null, null,
              detalle: "Venía de la planilla desde el 24/11/2026 sin fecha de fin. Hay que cerrarla o matarla.");

            // ── Las de plazo largo, que siguen abiertas ───────────────────────
            T("Desarrollar área corporativa para empresas", "Nuevos proyectos", "Facu", "Lucho", F(15, 1, 2027));
            T("Desarrollar alquiler de autos: estrategia de ventas y tarifario", "Nuevos proyectos", "Lucho", "Facu", F(15, 1, 2027));
            T("Desarrollar estrategia de ventas en Buenos Aires", "Turismo desde Buenos Aires", "Facu", null, null,
              detalle: "En la planilla figuraba como tarea futura.");
            T("Tren Solar y derivados", "Nuevos proyectos", "Facu", "Laucha", F(15, 12, 2026));
            T("Reorganizar el Google Drive: borrar lo que no va", "Correcciones en archivos", "Laucha", null, F(10, 12, 2026));
            T("Invertir en Google Ads", "Nuevos proyectos", "Laucha", "Lucho", F(10, 12, 2026));

            // ── Las de la última quincena de diciembre ────────────────────────
            T("Control costos sistema vs operativo", "Sistema de reservas", "Laucha", "Facu", F(19, 12, 2026));
            T("Grupos de Facebook para La Combi", "Redes sociales", "Laucha", null, F(17, 12, 2026));
            T("Civitatis", "Nuevos proyectos", "Laucha", null, F(20, 12, 2026));
            T("Control combis: página e info de excursiones", "Página web", "Laucha", "Facu", F(16, 12, 2026));
            T("Terminar de controlar Ulalen", "Excursiones y travesías", "Laucha", null, F(17, 12, 2026));
            T("Sistema de travesías con Canuto", "Sistema de reservas", "Laucha", null, F(17, 12, 2026));
            T("Hablar con Alexia", "Otro", "Laucha", null, F(16, 12, 2026));
            T("Costos Alto Calilegua", "Excursiones y travesías", "Lucho", null, F(16, 12, 2026));
            T("Organizar temas de la reunión con Canuto Trekking", "Otro", "Todos", null, F(17, 12, 2026));
            T("Mail a Alejandrina de Civitatis (consultar a Boca)", "Correo electrónico", "Facu", null, F(17, 12, 2026));
            T("Recontacto a clientes de travesías 2027", "Atención CRM", "Facu", "Lucho", F(22, 12, 2026));
            T("Recontacto por WhatsApp a todos los restantes", "Atención CRM", "Facu", "Lucho", F(26, 12, 2026),
              detalle: "En ese WhatsApp ofrecer un 5% de descuento a grupos de 3 pax y 10% a grupos de 4 pax.");
            T("Hablar con el contador por el cobro del extranjero", "Agencia: legal y administrativo", "Laucha", null, F(21, 12, 2026));
            T("Contestar el mail con la propuesta al búlgaro", "Correo electrónico", "Facu", "Lucho", F(22, 12, 2026));
            T("Verificar qué pasó con la plataforma española", "Nuevos proyectos", "Facu", null, F(21, 12, 2026));
            T("Alquiler, pagos y saldos de autos RADA", "Reservas de RADA", "Facu", null, F(23, 12, 2026));
            T("Agencia – Maxi – requisitos siguientes", "Agencia: legal y administrativo", "Facu", null, F(31, 12, 2026));

            db.SaveChanges();
        }
    }
}
