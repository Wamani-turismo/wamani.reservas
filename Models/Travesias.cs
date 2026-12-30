using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;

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

    // Como se calcula la cantidad de una fila de costo. Son tres y nada mas:
    //
    //   Por pasajero : lo paga cada uno de los que viajan.
    //   Por guia     : lo mismo pero para los guias, y ACA se libera. Si el refugio
    //                  no le cobra a un guia, se elige 1 liberado y la fila baja sola;
    //                  si no le cobra a ninguno de los dos, se eligen 2.
    //   Fijo         : se paga una vez, vaya la gente que vaya. La camioneta, la
    //                  traffic, el arriero, las mulas. La cantidad la ponen ellos.
    //
    // La cuenta es siempre cantidad x precio x dias, y los dias casi siempre son 1:
    // cada comida y cada noche es su propia fila. Los dias son para lo que se paga
    // por jornada: el sueldo del guia, el arriero, las mulas.
    // LOS GRUPOS SON LOS DIAS DE LA TRAVESIA.
    //
    // Antes se agrupaba por rubro (comidas, traslados, hospedajes). Lautaro lo
    // quiere por dia: el dia 1 es el traslado de Humahuaca a Iruya + la cena de
    // bienvenida + la noche en Iruya, todo junto, que es como se opera. Abajo de
    // todos los dias van los gastos del guia, y al final los seguros.
    public static class GrupoDia
    {
        public const string Guia    = "Gastos del guía";
        // "Extra" es el cajon de lo que no es de un dia: el arriero, las mulas,
        // los snacks, el seguro. Lo arma Lautaro como quiere.
        public const string Extra = "Extra";
        public const string SinDia  = "Sin día asignado";

        public static string Dia(int n) => $"Día {n}";

        // DONDE SE DUERME CADA DIA. Se carga en la travesia, un lugar por linea
        // (o separados por coma) y en orden: el primero es el dia 1.
        public static string[] Lugares(string? texto)
            => (texto ?? "").Split(new[] { '\n', '\r', ',', ';' },
                                   StringSplitOptions.RemoveEmptyEntries)
                            .Select(x => x.Trim())
                            .Where(x => x.Length > 0)
                            .ToArray();

        // Como se LEE el grupo en pantalla: "Día 2" con los lugares cargados se
        // lee "Día 2 · Chiyayoc". Lo que se GUARDA en cada fila sigue siendo
        // "Día 2" a secas, asi cambiarle el lugar a un dia no mueve ni una fila.
        public static string Etiqueta(string? grupo, string? lugares)
        {
            var g = (grupo ?? "").Trim();
            var n = Rango(g);
            if (n < 1 || n > 60) return g;      // no es un dia
            var l = Lugares(lugares);
            return n <= l.Length ? $"{g} · {l[n - 1]}" : g;
        }

        // La lista que se ofrece para una travesia de tantos dias.
        public static string[] Para(int dias)
        {
            var l = new System.Collections.Generic.List<string>();
            for (var i = 1; i <= Math.Max(1, dias); i++) l.Add(Dia(i));
            l.Add(Guia); l.Add(Extra); l.Add(SinDia);
            return l.ToArray();
        }

        // En que orden se muestran: primero los dias, despues lo que no es de un
        // dia, despues el guia y al final los seguros.
        public static int Rango(string? grupo)
        {
            var g = (grupo ?? "").Trim();
            var m = System.Text.RegularExpressions.Regex.Match(g, @"^D[ií]a\s+(\d+)");
            if (m.Success && int.TryParse(m.Groups[1].Value, out var n)) return n;
            if (g == Guia)    return 90;
            if (g == Extra)   return 95;
            return 80;
        }

        // Pasa un grupo viejo (Comidas, Traslados...) al nuevo. El dia sale del
        // nombre, que ya viene escrito "Día 2 · Almuerzo en marcha".
        public static string Modernizar(string? grupo, string? nombre, string? bas)
        {
            var g = (grupo ?? "").Trim();
            // El grupo "Seguros" de la primera version pasa a ser "Extra".
            if (g == "Seguros") return Extra;
            // Si ya es un grupo nuevo, se deja como esta.
            if (Rango(g) != 80 || g == SinDia) return g;

            var n = (nombre ?? "").Trim();
            var m = System.Text.RegularExpressions.Regex.Match(n, @"^D[ií]a\s+(\d+)");
            if (m.Success) return Dia(int.Parse(m.Groups[1].Value));

            var bajo = n.ToLowerInvariant();
            if (bajo.Contains("seguro"))
                return bas == BaseCosto.Guia ? Guia : Extra;
            if (bajo.Contains("sueldo de los gu")) return Guia;

            return SinDia;
        }
    }

    public static class BaseCosto
    {
        public const string Pax   = "Por pasajero";
        public const string Guia  = "Por guía";
        public const string Fijo  = "Fijo (lo paga el grupo)";

        public static readonly string[] Todas = new[] { Pax, Guia, Fijo };

        public static string Valida(string? b)
            => Array.IndexOf(Todas, b) >= 0 ? b! : Pax;

        // Los nombres viejos, de cuando una sola fila mezclaba pasajeros y guias.
        public static string Modernizar(string? b) => b switch
        {
            "Pasajeros y guías" => Pax,     // se parte en dos filas (ver TravSeed)
            "Sólo guías"  => Guia,
            "Vehículos"         => Fijo,
            "Equipo"                  => Fijo,
            "Fijo"                    => Fijo,
            _ => Valida(b)
        };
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

        // El lugar de cada dia, en orden, separados por coma: "Iruya, Chiyayoc,
        // Rodeo Colorado, Cuesta Azul, Nazareno". Es solo para LEER mejor la
        // lista de dias; no cambia ninguna cuenta.
        [MaxLength(400)]
        [Display(Name = "Lugar de cada dia")]
        public string? Lugares { get; set; }

        [Display(Name = "Precio por persona")]
        public decimal Precio { get; set; }

        [Range(1, 60)]
        [Display(Name = "Cupos")]
        public int Cupos { get; set; } = 20;

        [Range(1, 60)]
        [Display(Name = "Minimo para salir")]
        public int Minimo { get; set; } = 4;

        // Guias de referencia para el simulador de costos. En cada salida real
        // manda la regla de uno cada 6 pasajeros (ver TravCalc.GuiasSugeridos).
        [Range(0, 10)]
        [Display(Name = "Cuantos guias van")]
        public int Guias { get; set; } = 1;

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

        // CUANTOS GUIAS LIBERARON en esta fila. Solo vale en las filas "Por guia":
        // si el refugio no le cobra a uno, va 1; si no le cobra a ninguno, va 2.
        // En la plantilla casi siempre es 0 y se elige salida por salida.
        [Range(0, 10)]
        [Display(Name = "Guias liberados")]
        public int Liberados { get; set; }

        // Quedan de la version anterior; ya no se usan.
        public bool Liberable { get; set; }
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

        // QUIEN LO TOCO POR ULTIMA VEZ. El nombre de usuario y el dia, para
        // poder mirar una fila y saber de quien fue el numero que esta ahi.
        // Trabajamos de a dos empresas: el error tiene que tener nombre.
        [MaxLength(80)]  public string? QuienToco { get; set; }
        public DateTime? TocadoEl { get; set; }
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

        // CUANTOS GUIAS VAN EN ESTA SALIDA.
        // Por defecto no se carga: lo calcula la regla de uno cada 6 pasajeros
        // (TravCalc.GuiasSugeridos). Si en esta salida se decide otra cosa, se
        // tilda GuiasManual y manda este numero.
        [Range(0, 10)]
        [Display(Name = "Cuantos guias van")]
        public int Guias { get; set; } = 1;

        [Display(Name = "Los guias los pongo yo")]
        public bool GuiasManual { get; set; }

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

        [MaxLength(160)]
        [Display(Name = "Mail")]
        public string? Email { get; set; }

        [MaxLength(300)]
        [Display(Name = "Nota")]
        public string? Nota { get; set; }

        [Display(Name = "Cargada el")]
        public DateTime Creada { get; set; } = DateTime.Today;


        // QUIEN LO TOCO POR ULTIMA VEZ. El nombre de usuario y el dia, para
        // poder mirar una fila y saber de quien fue el numero que esta ahi.
        // Trabajamos de a dos empresas: el error tiene que tener nombre.
        [MaxLength(80)]  public string? QuienToco { get; set; }
        public DateTime? TocadoEl { get; set; }

        public decimal Total => Pax * PrecioPorPersona;
    }

    // Un cobro de una reserva. Quien dice por que cuenta entro.
    // LOS PASAJEROS DE UN GRUPO.
    //
    // El seguro pide nombre, documento y fecha de nacimiento de cada persona que
    // sube. Sin esos tres datos la persona NO esta cubierta, asi que la pantalla
    // de reservas avisa en rojo cuando falta alguno. Tabla propia, como todo lo
    // de travesias: no toca los Pasajeros de Wamani.
    public class TravPasajero
    {
        public int Id { get; set; }
        public int ReservaId { get; set; }

        [Required, MaxLength(160)]
        [Display(Name = "Nombre y apellido")]
        public string NombreCompleto { get; set; } = "";

        [MaxLength(20)]
        [Display(Name = "Documento")]
        public string? Dni { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Fecha de nacimiento")]
        public DateTime? FechaNacimiento { get; set; }

        [MaxLength(60)]
        [Display(Name = "Telefono")]
        public string? Telefono { get; set; }

        // Listo para el seguro
        public bool Completo => !string.IsNullOrWhiteSpace(NombreCompleto)
                             && !string.IsNullOrWhiteSpace(Dni)
                             && FechaNacimiento.HasValue;
    }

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

        // El comprobante que mando el cliente (la captura de la transferencia).
        // Igual que en la reserva de Wamani: lo arma Services/Adjuntos.
        [Display(Name = "Comprobante")]
        public string? Comprobante { get; set; }

        // QUIEN CARGO ESTE COBRO Y CUANDO. Ojo: "Quien" de arriba dice a que
        // cuenta entro la plata, que es otra cosa. Esto dice quien lo escribio.
        // Es la tabla de la plata que entra y trabajamos de a dos empresas: si
        // manana aparece un cobro mal puesto, tiene que tener nombre.
        [MaxLength(80)]  public string? QuienToco { get; set; }
        public DateTime? TocadoEl { get; set; }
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

        // DE QUE FILA DE LA PLANTILLA SALIO. Se guarda el id, no el nombre: asi
        // renombrar un costo le cambia el nombre a la fila en vez de crear otra.
        public int CostoId { get; set; }

        [Display(Name = "Precio")]  public decimal Precio { get; set; }
        [Display(Name = "Cuantos")] public int Cuantos { get; set; } = 1;
        [Display(Name = "Dias")]    public int Dias { get; set; } = 1;

        [MaxLength(200)] public string? Nota { get; set; }
        [MaxLength(120)] public string? AConfirmar { get; set; }
        public int Orden { get; set; }

        // "ME LO LIBERARON". Cuantos guias no pagan ESTA comida o ESTE hospedaje.
        // Antes esto vivia en una nota y no entraba en ninguna cuenta.
        [Range(0, 10)]
        [Display(Name = "Guias liberados")]
        public int Liberados { get; set; }

        // Quedan de la version anterior; ya no se usan.
        public bool Liberable { get; set; }
        public bool EsGuia { get; set; }
        public bool LibreGuia1 { get; set; }
        public bool LibreGuia2 { get; set; }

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

        // Los comprobantes de pago que se suben (uno o varios). Se guarda igual
        // que en el operativo de Wamani: el texto lo arma Services/Adjuntos.
        [Display(Name = "Comprobante")]
        public string? Comprobante { get; set; }

        // LA NOTA ES DE ESTA SALIDA, NO DEL MOLDE. Se prende sola cuando alguien
        // escribe en el operativo una nota distinta a la que dicen los costos de
        // la travesia. Mientras este apagada, la nota baja del molde cada vez que
        // se guardan los costos, igual que el precio.
        //
        // Sin esto la nota se escribia UNA SOLA VEZ EN LA VIDA: la primera copia
        // del molde ya dejaba la fila "con nota", y de ahi en mas ningun cambio en
        // los costos volvia a entrar. Paso con los viaticos del guia de Alto
        // Calilegua (29/12/2026): se corrigio el detalle en los costos, el precio
        // bajo a las dos salidas y la nota se quedo con la version vieja.
        public bool NotaPropia { get; set; }

        // QUIEN LO TOCO POR ULTIMA VEZ. El nombre de usuario y el dia, para
        // poder mirar una fila y saber de quien fue el numero que esta ahi.
        // Trabajamos de a dos empresas: el error tiene que tener nombre.
        [MaxLength(80)]  public string? QuienToco { get; set; }
        public DateTime? TocadoEl { get; set; }

        public bool EsDeGuias => Base == BaseCosto.Guia;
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

        // QUIEN LO TOCO POR ULTIMA VEZ. El nombre de usuario y el dia, para
        // poder mirar una fila y saber de quien fue el numero que esta ahi.
        // Trabajamos de a dos empresas: el error tiene que tener nombre.
        [MaxLength(80)]  public string? QuienToco { get; set; }
        public DateTime? TocadoEl { get; set; }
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
