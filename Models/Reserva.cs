using System;
using System.ComponentModel.DataAnnotations;

namespace Wamani.Reservas.Models
{
    // Una reserva de excursión de la agencia Wamani (Jujuy).
    // Todos los montos están en PESOS ARGENTINOS.
    public class Reserva
    {
        // Nombre con el que se cargan las reservas viejas (previas al sistema).
        // No tienen plata cargada: cuentan como registro pero no mueven Finanzas.
        public const string NombreHistorica = "Reservas Históricas";

        public int Id { get; set; }

        // ---------- Excursión elegida ----------
        // Referencia al catálogo (para elegir de la lista)
        [Display(Name = "Excursión")]
        public int? ExcursionId { get; set; }

        // Nombre de la excursión guardado en el momento de la reserva (por si después
        // se cambia el precio o el nombre en el catálogo, esta reserva no se altera).
        [MaxLength(120)]
        public string Excursion { get; set; } = "";

        // Precio por persona congelado al momento de cargar la reserva
        [Range(0, 999999999)]
        [Display(Name = "Precio por persona")]
        public decimal PrecioPorPersona { get; set; }

        // Si es true, el precio por persona lo puso el operador A MANO (ej: 1 sola
        // persona que paga tarifa especial). Si es false, sale del catálogo de la excursión.
        [Display(Name = "Precio manual")]
        public bool PrecioManual { get; set; } = false;

        // Mínimo de personas congelado (para el aviso)
        public int MinimoPersonas { get; set; } = 2;

        // Copiado de la excursión: si es travesía, el saldo se cobra 7 días antes; si no, 4.
        public bool EsTravesia { get; set; } = false;

        // ---------- Datos del pasajero ----------
        [Required(ErrorMessage = "Poné el nombre de la persona")]
        [MaxLength(160)]
        [Display(Name = "Nombre del pasajero")]
        public string NombreCliente { get; set; } = "";

        [Range(1, 200, ErrorMessage = "Tiene que ser al menos 1 persona")]
        [Display(Name = "Cantidad de personas")]
        public int CantidadPersonas { get; set; } = 1;

        [MaxLength(40)]
        [Display(Name = "Teléfono")]
        public string? Telefono { get; set; }

        [MaxLength(160)]
        [EmailAddress(ErrorMessage = "Revisá el mail, no parece válido")]
        [Display(Name = "Mail")]
        public string? Email { get; set; }

        [Required]
        [DataType(DataType.Date)]
        [Display(Name = "Fecha desde")]
        public DateTime FechaDesde { get; set; } = DateTime.Today;

        [Required]
        [DataType(DataType.Date)]
        [Display(Name = "Fecha hasta")]
        public DateTime FechaHasta { get; set; } = DateTime.Today;

        // ---------- Plata ----------
        [Range(0, 100, ErrorMessage = "El descuento va de 0 a 100")]
        [Display(Name = "Descuento (%)")]
        public decimal DescuentoPct { get; set; } = 0m;

        // Descuento en PESOS (además del %), por ejemplo cuando hay menores que no pagan
        [Range(0, 999999999)]
        [Display(Name = "Descuento ($)")]
        public decimal DescuentoMonto { get; set; } = 0m;

        [MaxLength(160)]
        [Display(Name = "Motivo del descuento")]
        public string? DescuentoMotivo { get; set; }

        // Cuántos menores van (para tenerlo en cuenta al armar la salida)
        [Range(0, 200)]
        [Display(Name = "Menores")]
        public int CantidadMenores { get; set; } = 0;

        // ---------- Seña ----------
        [Range(0, 999999999)]
        [Display(Name = "Seña - monto")]
        public decimal? SenaMonto { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Seña - día")]
        public DateTime? SenaFecha { get; set; }

        [MaxLength(80)]
        [Display(Name = "Seña - quién la recibió")]
        public string? SenaRecibioPor { get; set; }

        public string? SenaComprobante { get; set; }

        // ---------- Saldo ----------
        [Range(0, 999999999)]
        [Display(Name = "Saldo - monto")]
        public decimal? SaldoMonto { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Saldo - día")]
        public DateTime? SaldoFecha { get; set; }

        [MaxLength(80)]
        [Display(Name = "Saldo - quién lo recibió")]
        public string? SaldoRecibioPor { get; set; }

        public string? SaldoComprobante { get; set; }

        // ---------- De dónde vino el cliente ----------
        // Sirve para saber qué canal trae ventas de verdad (no clics: plata).
        // Origen es el canal; OrigenDetalle sólo se usa cuando el canal es una
        // agencia o plataforma (Ulalén, Civitatis...) y guarda cuál fue.
        // Se deja en texto libre a propósito: la lista de plataformas crece sola
        // y no hay que tocar el código cada vez que se suma una nueva.
        [MaxLength(40)]
        [Display(Name = "¿De dónde vino?")]
        public string? Origen { get; set; }

        [MaxLength(80)]
        [Display(Name = "¿Cuál agencia o plataforma?")]
        public string? OrigenDetalle { get; set; }

        // Lo que se muestra en las listas: "Civitatis" en vez de "Agencia o plataforma".
        public string OrigenTexto()
        {
            if (string.IsNullOrWhiteSpace(Origen)) return "—";
            if (!string.IsNullOrWhiteSpace(OrigenDetalle)) return OrigenDetalle!.Trim();
            return Origen!;
        }

        // Las opciones del desplegable, en un solo lugar.
        public const string OrigenAgencia = "Agencia o plataforma";

        // "La Combi" es un canal propio, no una agencia: la reserva entra sola por el
        // formulario público de La Combi y nadie la carga a mano. Está en la lista para
        // que esas reservas se puedan abrir y volver a guardar sin perder de dónde vinieron.
        public const string OrigenCombi = "La Combi";

        public static readonly string[] OrigenesPosibles = new[]
        {
            "Página web",
            "Instagram",
            "Facebook",
            "TikTok",
            "WhatsApp directo",
            "Recomendación",
            OrigenCombi,
            OrigenAgencia,
            "Repite",
            "Otro"
        };

        // ---------- Estado ----------
        // Si es NULL => el estado se calcula solo por los pagos.
        // Si tiene un valor ("Pendiente"/"Señado"/"Pagado") => lo forzó el usuario a mano.
        [MaxLength(20)]
        public string? EstadoManual { get; set; }

        // Cuándo se cargó la reserva
        public DateTime CreadaEl { get; set; } = DateTime.Now;

        // ---------- Cálculos automáticos ----------

        // Precio × personas (antes del descuento)
        public decimal Subtotal()
            => Math.Round(PrecioPorPersona * CantidadPersonas, 2);

        // Total: al subtotal se le aplica el % y después se le resta el descuento en pesos
        public decimal TotalConDescuento()
        {
            var conPorcentaje = Subtotal() * (1 - DescuentoPct / 100m);
            var total = conPorcentaje - DescuentoMonto;
            return Math.Round(total < 0 ? 0 : total, 2);
        }

        // Cuánto se cobró (seña + saldo)
        public decimal Cobrado()
            => (SenaMonto ?? 0m) + (SaldoMonto ?? 0m);

        // Cuánto falta cobrar
        public decimal Pendiente()
        {
            var falta = TotalConDescuento() - Cobrado();
            return falta <= 0.01m ? 0m : Math.Round(falta, 2);
        }

        public bool EstaPaga() => Pendiente() == 0m;

        // Estado sugerido según los pagos
        public string EstadoCalculado()
        {
            if (Cobrado() <= 0m) return "Pendiente";
            if (Pendiente() == 0m) return "Pagado";
            return "Señado";
        }

        // Estado que se muestra (manual si lo forzaron, si no el calculado)
        public string EstadoActual()
            => string.IsNullOrEmpty(EstadoManual) ? EstadoCalculado() : EstadoManual;

        // Cuántos pasajeros faltan para llegar al mínimo de esta salida (0 si ya llega)
        public int FaltanParaMinimo()
            => Math.Max(0, MinimoPersonas - CantidadPersonas);

        public bool LlegaAlMinimo() => FaltanParaMinimo() == 0;

        // ---------- Cobro del saldo ----------
        // Días antes del inicio en que hay que cobrar el saldo (4 excursión / 7 travesía)
        public int DiasAvisoSaldo() => EsTravesia ? 7 : 4;

        // El ÚLTIMO día para que el cliente pague el saldo (así se lo dice el comprobante),
        // que es el mismo día en que nosotros empezamos a reclamárselo.
        public DateTime FechaAvisoSaldo() => FechaDesde.Date.AddDays(-DiasAvisoSaldo());

        // ¿Hay que cobrarle el saldo AHORA? (queda saldo, la salida no pasó y ya entró
        // en la ventana de cobro según sea excursión o travesía)
        public bool HayQueCobrarSaldo(DateTime hoy)
            => Pendiente() > 0m
               && FechaDesde.Date >= hoy.Date
               && hoy.Date >= FechaAvisoSaldo();
    }
}
