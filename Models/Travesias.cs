using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Wamani.Reservas.Models
{
    // ======================================================================
    //  TRAVESIAS CON CANUTO TREKKING
    // ======================================================================
    //
    //  Tres travesias que Wamani opera AL 50/50 con Canuto Trekking:
    //  Iruya-Nazareno, Tilcara-Calilegua y Alto Calilegua.
    //
    //  POR QUE TIENE TABLAS PROPIAS Y NO USA LAS DEL SISTEMA
    //  -----------------------------------------------------
    //  Esta plata NO es de Wamani: la mitad es de Canuto. Si las reservas y los
    //  gastos de estas travesias entraran por las tablas de siempre, la caja de
    //  Wamani, Finanzas, Compromisos y Rentabilidad contarian como propia una
    //  plata que hay que repartir, y el arqueo contra el banco dejaria de cerrar.
    //
    //  Por eso TODO lo de las travesias vive en estas tablas aparte (Trav*) y
    //  NINGUNA pantalla vieja las mira. Ni la caja, ni los gastos, ni los extras.
    //  Es un sistema entero adentro del sistema, con su propia caja.
    //
    //  Lo unico que comparte con el resto es la piel (el CSS) y el login.
    // ======================================================================

    // Las dos empresas. Se guarda el texto para que se lea solo en la base.
    public static class Socio
    {
        public const string Wamani = "Wamani";
        public const string Canuto = "Canuto";
        public static readonly string[] Todos = new[] { Wamani, Canuto };
        public static string Valido(string? q) => q == Canuto ? Canuto : Wamani;
        public static string Otro(string q) => q == Canuto ? Wamani : Canuto;
    }

    // Como se calcula la cantidad de una fila de costo. Es la misma idea de
    // EtapaExcursion: cantidad x precio x dias, y lo unico que cambia es de
    // donde sale la cantidad.
    public static class BaseCosto
    {
        public const string Pax       = "Por pasajero";      // solo la gente que paga
        public const string PaxGuias  = "Pasajeros y guías"; // la gente + los guias
        public const string Guias     = "Sólo guías";
        public const string Vehiculo  = "Vehículos";         // la cantidad la ponen ellos
        public const string Equipo    = "Equipo";            // guias, arrieros, mulas
        public const string Fijo      = "Fijo";              // uno solo, salga lo que salga

        public static readonly string[] Todas = new[]
            { Pax, PaxGuias, Guias, Vehiculo, Equipo, Fijo };

        public static string Valida(string? b)
            => Array.IndexOf(Todas, b) >= 0 ? b! : Pax;
    }

    // Una travesia compartida. Es la PLANTILLA: el nombre, los dias, a cuanto se
    // vende y cuantos lugares tiene. Los costos cuelgan de aca (TravCosto).
    public class TravTravesia
    {
        public int Id { get; set; }

        [Required, MaxLength(120)]
        [Display(Name = "Travesia")]
        public string Nombre { get; set; } = "";

        [MaxLength(300)]
        [Display(Name = "De que se trata")]
        public string? Detalle { get; set; }

        [Range(1, 30)]
        [Display(Name = "Dias")]
        public int Dias { get; set; } = 5;

        [Display(Name = "Precio por persona")]
        public decimal Precio { get; set; }

        [Range(1, 60)]
        [Display(Name = "Cupos")]
        public int Cupos { get; set; } = 20;

        [Range(1, 60)]
        [Display(Name = "Minimo para salir")]
        public int Minimo { get; set; } = 4;

        [Display(Name = "Orden")]
        public int Orden { get; set; }

        [Display(Name = "Activa")]
        public bool Activa { get; set; } = true;
    }

    // Una fila de costo de la PLANTILLA de una travesia.
    //
    // La fila contesta tres preguntas que antes no tenian lugar:
    //   - para quien es (Base: pasajeros, pasajeros+guias, solo guias...)
    //   - se puede liberar (Liberable: el refugio no cobra el guia)
    //   - cuanto sale (Precio x Cantidad x Dias)
    public class TravCosto
    {
        public int Id { get; set; }
        public int TravesiaId { get; set; }

        [Required, MaxLength(140)]
        [Display(Name = "Concepto")]
        public string Nombre { get; set; } = "";

        [MaxLength(40)]
        [Display(Name = "Grupo")]
        public string Grupo { get; set; } = "Gastos";

        [MaxLength(30)]
        [Display(Name = "Para quien es")]
        public string Base { get; set; } = BaseCosto.Pax;

        [Display(Name = "Precio")]
        public decimal Precio { get; set; }

        // Para Vehiculo y Equipo: cuantas unidades. Para el resto no se usa.
        [Display(Name = "Cuantos")]
        public int Cuantos { get; set; } = 1;

        [Display(Name = "Dias")]
        public int Dias { get; set; } = 1;

        // Si esta fila la puede liberar el refugio para un guia (comida u hospedaje)
        [Display(Name = "Se puede liberar")]
        public bool Liberable { get; set; }

        // Marca la fila de los guias: de ahi sale cuantos guias van.
        [Display(Name = "Es la fila de los guias")]
        public bool EsGuia { get; set; }

        [MaxLength(200)]
        [Display(Name = "Nota")]
        public string? Nota { get; set; }

        // Texto rojo "a confirmar" para lo que todavia no esta cerrado
        [MaxLength(120)]
        [Display(Name = "A confirmar")]
        public string? AConfirmar { get; set; }

        [Display(Name = "Orden")]
        public int Orden { get; set; }
    }

    // UNA SALIDA: la travesia en una fecha concreta.
    //
    // Igual que La Combi, la fecha existe antes de vender: se publica y la gente
    // reserva sobre ella.
    public class TravFecha
    {
        public int Id { get; set; }
        public int TravesiaId { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Fecha de salida")]
        public DateTime Fecha { get; set; } = DateTime.Today;

        [Range(1, 60)]
        [Display(Name = "Cupos")]
        public int Cupos { get; set; } = 20;

        // Abierta   = se carga y se mueve con libertad.
        // Cerrada   = la cuenta quedo congelada (ver los campos Rend*) y la
        //             rendicion paso a Compromisos. Recien aca Rentabilidad
        //             suma el 50% de cada uno.
        // Liquidada = la rendicion ya se pago y entro a la caja.
        [MaxLength(20)]
        [Display(Name = "Estado")]
        public string Estado { get; set; } = Abierta;

        public const string Abierta   = "Abierta";
        public const string Cerrada   = "Cerrada";
        public const string Liquidada = "Liquidada";

        public bool EstaAbierta => Estado == Abierta;
        public bool EstaCerrada => Estado != Abierta;

        // LA FOTO DEL CIERRE. Se congela el dia que se cierra la salida y no se
        // vuelve a calcular: si manana cambia un precio, la rendicion que ya se
        // acordo con Canuto no se mueve sola.
        [Display(Name = "Cerrada el")]
        public DateTime? CerradaEl { get; set; }
        public decimal RendIngresos { get; set; }
        public decimal RendGastos { get; set; }
        public decimal RendCadaUno { get; set; }
        // Ajuste: lo que Canuto le tiene que pasar a Wamani. Negativo = al reves.
        public decimal RendAjuste { get; set; }

        [MaxLength(300)]
        [Display(Name = "Nota")]
        public string? Nota { get; set; }

        public string DiaSemana()
        {
            var ci = System.Globalization.CultureInfo.GetCultureInfo("es-AR");
            var d = ci.DateTimeFormat.GetDayName(Fecha.DayOfWeek);
            return d.Length == 0 ? d : char.ToUpper(d[0]) + d.Substring(1);
        }
    }

    // Una reserva de una salida. Guarda QUIEN LA RECIBIO, que es lo que despues
    // permite saber por que cuenta entro la plata.
    public class TravReserva
    {
        public int Id { get; set; }
        public int FechaId { get; set; }

        [Required, MaxLength(160)]
        [Display(Name = "Titular")]
        public string Titular { get; set; } = "";

        [Range(1, 60)]
        [Display(Name = "Personas")]
        public int Pax { get; set; } = 1;

        [Display(Name = "Precio por persona")]
        public decimal PrecioPorPersona { get; set; }

        [MaxLength(20)]
        [Display(Name = "Quien la recibio")]
        public string Quien { get; set; } = Socio.Wamani;

        [MaxLength(60)]
        [Display(Name = "Telefono")]
        public string? Telefono { get; set; }

        [MaxLength(300)]
        [Display(Name = "Nota")]
        public string? Nota { get; set; }

        [Display(Name = "Cargada el")]
        public DateTime Creada { get; set; } = DateTime.Today;

        public decimal Total => Pax * PrecioPorPersona;
    }

    // Un cobro de una reserva. Quien dice por que cuenta entro.
    public class TravPago
    {
        public int Id { get; set; }
        public int ReservaId { get; set; }

        [MaxLength(30)]
        [Display(Name = "Que es")]
        public string Tipo { get; set; } = "Sena";

        [Display(Name = "Monto")]
        public decimal Monto { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Fecha")]
        public DateTime Fecha { get; set; } = DateTime.Today;

        [MaxLength(20)]
        [Display(Name = "A que cuenta entro")]
        public string Quien { get; set; } = Socio.Wamani;

        [MaxLength(200)]
        [Display(Name = "Nota")]
        public string? Nota { get; set; }
    }

    // EL OPERATIVO DE UNA SALIDA: la copia de la plantilla, congelada.
    //
    // Se copia la primera vez que se abre el operativo, igual que en el resto del
    // sistema: cambiar un precio en la plantilla NO toca las salidas ya abiertas.
    public class TravGasto
    {
        public int Id { get; set; }
        public int FechaId { get; set; }

        [Required, MaxLength(140)]
        [Display(Name = "Concepto")]
        public string Nombre { get; set; } = "";

        [MaxLength(40)] public string Grupo { get; set; } = "Gastos";
        [MaxLength(30)] public string Base { get; set; } = BaseCosto.Pax;

        [Display(Name = "Precio")]  public decimal Precio { get; set; }
        [Display(Name = "Cuantos")] public int Cuantos { get; set; } = 1;
        [Display(Name = "Dias")]    public int Dias { get; set; } = 1;

        public bool Liberable { get; set; }
        public bool EsGuia { get; set; }
        [MaxLength(200)] public string? Nota { get; set; }
        [MaxLength(120)] public string? AConfirmar { get; set; }
        public int Orden { get; set; }

        // "ME LO LIBERARON". Un tilde por guia, en la fila de ESE hospedaje o
        // ESA comida. Antes esto vivia en una nota y no entraba en ninguna cuenta.
        [Display(Name = "Liberaron al guia 1")] public bool LibreGuia1 { get; set; }
        [Display(Name = "Liberaron al guia 2")] public bool LibreGuia2 { get; set; }

        // QUIEN LO PAGA. Wamani o Canuto. Y si ademas queda FUERA del reparto
        // (lo absorbe quien lo puso y no se divide al 50).
        [MaxLength(20)]
        [Display(Name = "Quien lo paga")]
        public string Paga { get; set; } = Socio.Wamani;

        [Display(Name = "Fuera del reparto")]
        public bool FueraDelReparto { get; set; }

        // La plata, igual que en el resto del sistema: sena + saldo, o el total
        // de una con su fecha.
        [Display(Name = "Sena")]  public decimal Sena { get; set; }
        [Display(Name = "Saldo")] public decimal Saldo { get; set; }
        [DataType(DataType.Date)] public DateTime? FechaSena { get; set; }
        [DataType(DataType.Date)] public DateTime? FechaSaldo { get; set; }

        // Tilde de "ya esta pagado entero" para el que no quiere cargar importes.
        [Display(Name = "Pagado")]
        public bool Pagado { get; set; }

        public int LiberadosCuenta => (LibreGuia1 ? 1 : 0) + (LibreGuia2 ? 1 : 0);
    }

    // Gastos e ingresos que no salen de la plantilla: la pauta, una propina,
    // una venta suelta. Si tiene FechaId es de esa salida; si no, del conjunto.
    public class TravExtra
    {
        public int Id { get; set; }
        public int? FechaId { get; set; }

        [MaxLength(20)]
        [Display(Name = "Que es")]
        public string Tipo { get; set; } = "Gasto";   // Gasto | Ingreso

        [Required, MaxLength(160)]
        [Display(Name = "Concepto")]
        public string Concepto { get; set; } = "";

        [Display(Name = "Monto")]
        public decimal Monto { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Fecha")]
        public DateTime Fecha { get; set; } = DateTime.Today;

        [MaxLength(20)]
        [Display(Name = "Quien")]
        public string Quien { get; set; } = Socio.Wamani;

        // Si va al pozo comun (se reparte) o lo absorbe quien lo puso.
        [Display(Name = "Va al 50/50")]
        public bool Reparto { get; set; } = true;

        [MaxLength(300)]
        [Display(Name = "Nota")]
        public string? Nota { get; set; }
    }

    // La rendicion ya pagada: el momento en que la plata cambia de mano.
    // Cerrar congela el numero; liquidar lo mueve de verdad.
    public class TravLiquidacion
    {
        public int Id { get; set; }
        public int FechaId { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Fecha del pago")]
        public DateTime Fecha { get; set; } = DateTime.Today;

        // Positivo: Canuto le paso plata a Wamani. Negativo: al reves.
        [Display(Name = "Monto")]
        public decimal Monto { get; set; }

        [MaxLength(300)]
        [Display(Name = "Nota")]
        public string? Nota { get; set; }
    }
}
