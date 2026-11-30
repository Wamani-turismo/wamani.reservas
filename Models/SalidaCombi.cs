using System;
using System.ComponentModel.DataAnnotations;

namespace Wamani.Reservas.Models
{
    // UNA FECHA YA PROGRAMADA DE LA COMBI DE WAMANI.
    //
    // En todo el resto del sistema una salida no existe hasta que hay una reserva: la
    // fecha la escribe el operador en cada reserva y la salida se arma sola juntando las
    // reservas de ese día (ver Pages/Salidas.cshtml.cs). Con La Combi eso no sirve: la
    // fecha se decide ANTES de vender, se publica, y lo que se venden son BUTACAS de esa
    // salida. Hay que poder tener el 23/01 abierto con cero pasajeros y saber cuántos
    // lugares quedan.
    //
    // Por eso esta tabla, que es lo único exclusivo de la combi: la grilla de fechas.
    // La reserva sigue guardando su fecha como siempre, así que Operativo, Finanzas,
    // Rentabilidad, Compromisos y el comprobante no se enteran de que esto existe.
    public class SalidaCombi
    {
        public int Id { get; set; }

        [Display(Name = "Salida de La Combi")]
        public int ExcursionId { get; set; }

        [Required]
        [DataType(DataType.Date)]
        [Display(Name = "Fecha de la salida")]
        public DateTime Fecha { get; set; } = DateTime.Today;

        // Cuántos lugares tiene la combi de ESTA fecha. Se carga por salida y no se saca
        // del máximo de la excursión a propósito: una fecha se puede hacer con una traffic
        // de 19 y otra con una de 15, y el cupo es lo que define cuántas butacas vender.
        [Range(1, 60)]
        [Display(Name = "Butacas")]
        public int Butacas { get; set; } = 19;

        // Abierta  = se puede vender.
        // Confirmada = ya decidimos que sale (la decisión es nuestra, no la toma el sistema).
        // Cancelada = no se ofrece más (queda para el historial, no se borra).
        [MaxLength(20)]
        [Display(Name = "Estado")]
        public string Estado { get; set; } = EstadoAbierta;

        [MaxLength(300)]
        [Display(Name = "Nota")]
        public string? Nota { get; set; }

        public const string EstadoAbierta = "Abierta";
        public const string EstadoConfirmada = "Confirmada";
        public const string EstadoCancelada = "Cancelada";

        public static readonly string[] Estados = new[]
        {
            EstadoAbierta, EstadoConfirmada, EstadoCancelada
        };

        public static string EstadoValido(string? e)
            => Array.IndexOf(Estados, e) >= 0 ? e! : EstadoAbierta;

        // Se le pueden cargar reservas mientras no esté cancelada.
        public bool SePuedeVender() => Estado != EstadoCancelada;

        // El día de la semana escrito, que para este producto es dato: las salidas van
        // siempre el mismo día y un error de fecha se ve de una.
        public string DiaSemana()
        {
            var ci = System.Globalization.CultureInfo.GetCultureInfo("es-AR");
            var d = ci.DateTimeFormat.GetDayName(Fecha.DayOfWeek);
            return d.Length == 0 ? d : char.ToUpper(d[0]) + d.Substring(1);
        }
    }
}
