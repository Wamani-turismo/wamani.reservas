using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace Wamani.Reservas.Models
{
    // ─────────────────────────────────────────────────────────────────────────
    //  OBJETIVOS: el tablero de trabajo de los socios.
    //
    //  Reemplaza la planilla "TAREAS DE WAMANI" del Drive. La idea es la del
    //  sprint: cada quincena nos comprometemos a una cantidad de tareas, las
    //  vamos pasando de columna, y lo que no se cerró se arrastra a la
    //  siguiente con un contador a la vista (una tarea arrastrada tres veces
    //  no es una tarea, es una decisión que no se quiso tomar).
    //
    //  Tablas propias, sin ninguna relación con reservas ni con la plata: esto
    //  es organización interna y no tiene que poder tocar ningún número.
    // ─────────────────────────────────────────────────────────────────────────

    // La quincena de trabajo.
    public class Sprint
    {
        public int Id { get; set; }

        [MaxLength(80)]
        public string Nombre { get; set; } = "";

        public DateTime Desde { get; set; }
        public DateTime Hasta { get; set; }

        // Cuántas tareas se comprometieron al abrirlo. Se guarda al abrir para
        // poder comparar después contra lo que realmente se cerró: si no se
        // congela el número, al final del sprint "siempre cumplimos".
        public int Comprometidas { get; set; }

        public bool Cerrado { get; set; }
        public DateTime? CerradoEl { get; set; }

        [MaxLength(400)]
        public string? Balance { get; set; }

        public DateTime CreadoEl { get; set; } = DateTime.Now;

        public int Dias => (int)Math.Round((Hasta.Date - Desde.Date).TotalDays) + 1;
    }

    // Una tarea del tablero.
    public class Tarea
    {
        // Las columnas del tablero, en orden. "Buzón" es la primera a propósito:
        // ahí se vuelca lo que se nos va ocurriendo, sin pensarlo, y recién
        // después se reparte.
        public static readonly string[] Estados =
            { "Buzón", "Análisis", "En acción", "En pausa", "Terminada" };

        // Las 17 áreas de la hoja GENERAL de la planilla vieja.
        public static readonly string[] Areas =
        {
            "Atención CRM",
            "Agencia: legal y administrativo",
            "Escritura",
            "Textos de las PPT",
            "Página web",
            "Sistema de reservas",
            "Excursiones y travesías",
            "Nuevos proyectos",
            "Videos",
            "Caja",
            "Correcciones en archivos",
            "Redes sociales",
            "Correo electrónico",
            "Reservas de RADA",
            "Reservas del operativo",
            "Turismo desde Buenos Aires",
            "Reseñas",
            "Otro"
        };

        public static readonly string[] Personas = { "Laucha", "Facu", "Lucho", "Todos" };

        public int Id { get; set; }

        [Required(ErrorMessage = "Poné de qué se trata")]
        [MaxLength(200)]
        public string Titulo { get; set; } = "";

        [MaxLength(2000)]
        public string? Detalle { get; set; }

        [MaxLength(60)]
        public string Area { get; set; } = "";

        [MaxLength(20)]
        public string Responsable { get; set; } = "";

        [MaxLength(40)]
        public string? Apoyo { get; set; }

        [MaxLength(20)]
        public string Estado { get; set; } = "Buzón";

        // A qué sprint pertenece. Null = está en el buzón, todavía no se
        // comprometió para ninguna quincena.
        public int? SprintId { get; set; }

        // Para qué mes la pensamos. Se guarda el día 1 del mes. Null = sin
        // decidir. Es lo que permite planificar el mes que viene sin tener que
        // abrir todavía su sprint.
        public DateTime? Mes { get; set; }

        // Fecha límite (la columna FINALIZAR de la planilla vieja, que nunca
        // fue la fecha en que se terminó, sino hasta cuándo había tiempo).
        public DateTime? Limite { get; set; }

        // El renglón que se escribe a mano en la propia tarjeta, sin abrirla:
        // en "En pausa", por qué está frenada y de quién depende; en "Análisis",
        // qué hay que definir. Es lo que uno necesita leer de un vistazo en la
        // reunión, así que va en la tarjeta y no escondido en el detalle.
        // (La columna vieja "EsperandoA" quedó en la base; su contenido se
        // copió acá en la migración y ya no se usa.)
        [MaxLength(300)]
        public string? Nota { get; set; }

        // Quién escribió esa nota y cuándo. Una nota sin firma no sirve: en la
        // reunión hay que saber a quién preguntarle.
        [MaxLength(60)]
        public string? NotaPor { get; set; }

        public DateTime? NotaEl { get; set; }

        // Cuántas veces se pasó de un sprint al siguiente sin cerrarse.
        public int Arrastres { get; set; }

        // Posición dentro de su columna (para poder ordenarlas a mano).
        public int Orden { get; set; }

        public DateTime CreadaEl { get; set; } = DateTime.Now;

        [MaxLength(60)]
        public string? CreadaPor { get; set; }

        public DateTime? TerminadaEl { get; set; }

        [MaxLength(60)]
        public string? TerminadaPor { get; set; }

        // El otro socio que la miró y dijo que está cerrada de verdad. Sin
        // esto, "terminada" quiere decir lo que cada uno tenga en la cabeza.
        [MaxLength(60)]
        public string? AceptadaPor { get; set; }

        public DateTime? AceptadaEl { get; set; }

        // Las terminadas y aceptadas de sprints viejos se guardan pero salen
        // del tablero, para que no se llene de cosas cerradas hace meses.
        public bool Archivada { get; set; }

        // ---- ayudas para la pantalla ----

        // ¿La persona del tablero ("Laucha") y el usuario con el que alguien
        // entró al sistema ("Lautaro") son el mismo? Hacen falta las dos cosas
        // porque entre nosotros nos decimos de una manera y el usuario tiene el
        // nombre de verdad. Si el nombre no figura acá, no es nadie del
        // tablero: no se lo traba para nada.
        private static readonly Dictionary<string, string[]> MismaPersona =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["Laucha"] = new[] { "laucha", "lautaro", "lauti", "lau" },
                ["Facu"] = new[] { "facu", "facundo" },
                ["Lucho"] = new[] { "lucho", "luciano" },
            };

        public static bool EsLaMisma(string? persona, string? usuario)
        {
            if (string.IsNullOrWhiteSpace(persona) || string.IsNullOrWhiteSpace(usuario))
                return false;

            // "Todos" es de los tres: si trabara a todos nadie podría aceptar nada.
            if (!MismaPersona.TryGetValue(persona.Trim(), out var alias)) return false;

            var primer = usuario.Trim().Split(' ')[0].ToLowerInvariant();
            return alias.Contains(primer);
        }

        // ¿Esta tarea la hizo quien la está mirando? El que la hizo es el
        // responsable, no el que arrastró la tarjeta hasta Terminada.
        public bool EsDe(string? usuario) => EsLaMisma(Responsable, usuario);

        public bool EstaEnBuzon => Estado == "Buzón";
        public bool EstaTerminada => Estado == "Terminada";
        public bool Aceptada => !string.IsNullOrWhiteSpace(AceptadaPor);

        // ¿Se pasó de la fecha límite y todavía no está terminada?
        public bool Vencida(DateTime hoy) =>
            Limite.HasValue && !EstaTerminada && Limite.Value.Date < hoy.Date;

        // ¿Vence hoy o mañana?
        public bool Apura(DateTime hoy) =>
            Limite.HasValue && !EstaTerminada && !Vencida(hoy)
            && (Limite.Value.Date - hoy.Date).TotalDays <= 1;
    }

    // Cada vez que una tarea cambia de columna queda anotado quién la movió.
    // Es el mismo criterio que el registro de "quién cargó qué" de la plata:
    // si después hay que entender por qué algo se frenó dos semanas, el
    // historial lo dice y la memoria de nadie.
    public class TareaMovimiento
    {
        public int Id { get; set; }
        public int TareaId { get; set; }
        public DateTime Fecha { get; set; } = DateTime.Now;

        [MaxLength(60)]
        public string Quien { get; set; } = "";

        [MaxLength(20)]
        public string De { get; set; } = "";

        [MaxLength(20)]
        public string A { get; set; } = "";

        [MaxLength(200)]
        public string? Nota { get; set; }
    }
}
