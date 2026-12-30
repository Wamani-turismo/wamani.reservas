using System;
using System.Collections.Generic;
using System.Linq;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Services
{
    // ======================================================================
    //  LA CUENTA DE LAS TRAVESIAS CON CANUTO
    // ======================================================================
    //
    //  Un solo lugar donde se decide la plata de las travesias, igual que
    //  CajaCalc es el unico lugar donde se decide la caja de Wamani. Si manana
    //  hay que cambiar como se reparte, se cambia aca y cambia en las nueve
    //  pantallas a la vez.
    //
    //  LA REGLA DEL REPARTO, en cuatro renglones:
    //    1. Entra todo lo que cobraron los dos.
    //    2. Sale todo lo que pagaron los dos (salvo lo marcado fuera del reparto).
    //    3. Lo que queda se parte al medio.
    //    4. El que tiene de mas le pasa la diferencia al otro: eso es la rendicion.
    // ======================================================================
    public static class TravCalc
    {
        // ---------- UNA FILA ----------

        // Cuantas unidades lleva esta fila.
        //
        //   Por pasajero : tantas como personas viajan.
        //   Por guia     : tantos como guias van, MENOS los que liberaron en esta
        //                  fila. Aca es donde entra "me lo liberaron", en la comida
        //                  o el hospedaje donde paso y en ningun otro lado.
        //   Fijo         : las unidades que pusieron ellos. Una camioneta o dos.
        public static int Cantidad(TravGasto g, int pax, int guias)
            => g.Base switch
            {
                BaseCosto.Pax  => Math.Max(0, pax),
                BaseCosto.Guia => Math.Max(0, guias - Math.Max(0, g.Liberados)),
                _              => Math.Max(0, g.Cuantos)
            };

        public static int Cantidad(TravCosto c, int pax, int guias)
            => c.Base switch
            {
                BaseCosto.Pax  => Math.Max(0, pax),
                BaseCosto.Guia => Math.Max(0, guias - Math.Max(0, c.Liberados)),
                _              => Math.Max(0, c.Cuantos)
            };

        public static decimal Total(TravGasto g, int pax, int guias)
            => Cantidad(g, pax, guias) * g.Precio * Math.Max(1, g.Dias);

        public static decimal Total(TravCosto c, int pax, int guias)
            => Cantidad(c, pax, guias) * c.Precio * Math.Max(1, c.Dias);

        // Cuanta plata de esta fila ya salio. Si hay importes cargados mandan
        // ellos; si no, el tilde de "pagado" paga el total. Misma idea que
        // OperativoGasto.Pagos() del resto del sistema.
        public static decimal Pagado(TravGasto g, int pax, int guias)
        {
            var cargado = g.Sena + g.Saldo;
            if (cargado > 0) return cargado;
            return g.Pagado ? Total(g, pax, guias) : 0m;
        }

        public static decimal Pendiente(TravGasto g, int pax, int guias)
            => Math.Max(0m, Total(g, pax, guias) - Pagado(g, pax, guias));

        // ---------- CUANTOS FALTAN PAGAR ----------
        //
        // Lo que se necesita todos los dias en el operativo: se reservaron los
        // hospedajes de 3 personas, despues se anotan 4 mas, y hay que saber que a
        // ESE refugio le faltan pagar 4 pasajeros, no cuanta plata falta.
        //
        // La cuenta es simple: la plata cargada dividida lo que sale UNA unidad
        // (precio x dias). Lo que no llega a cubrir una unidad entera no cuenta.
        public static int UnidadesPagas(TravGasto g, int pax, int guias)
        {
            var cuantas = Cantidad(g, pax, guias);
            if (cuantas <= 0) return 0;
            if (g.Pagado && g.Sena + g.Saldo <= 0) return cuantas;   // el tilde paga todo

            var unitario = g.Precio * Math.Max(1, g.Dias);
            if (unitario <= 0) return cuantas;                        // gratis: nada que pagar

            var plata = Pagado(g, pax, guias);
            if (plata <= 0) return 0;
            return Math.Min(cuantas, (int)Math.Floor(plata / unitario));
        }

        public static int UnidadesQueFaltan(TravGasto g, int pax, int guias)
            => Math.Max(0, Cantidad(g, pax, guias) - UnidadesPagas(g, pax, guias));

        // Copia una fila de la plantilla al operativo de una salida.
        public static TravGasto DesdePlantilla(TravCosto c, int fechaId) => new TravGasto
        {
            FechaId    = fechaId,
            CostoId    = c.Id,
            Nombre     = c.Nombre,
            Grupo      = c.Grupo,
            Base       = c.Base,
            Precio     = c.Precio,
            Cuantos    = c.Cuantos,
            Dias       = c.Dias,
            Liberados  = c.Liberados,
            Nota       = c.Nota,
            AConfirmar = c.AConfirmar,
            Orden      = c.Orden,
            Paga       = Socio.Wamani
        };

        // CUANTOS GUIAS VAN. Un guia cada 6 pasajeros. Con 8 personas no se suma
        // otro guia (se va mucha plata): se le paga un poco mas al arriero para
        // que los acompañe de cerca. Por eso el numero se puede pisar a mano.
        public const int PaxPorGuia = 6;

        public static int GuiasSugeridos(int pax)
            => pax <= 0 ? 1 : (int)Math.Ceiling(pax / (double)PaxPorGuia);

        // ---------- UNA SALIDA ----------

        // Todo lo que hay que saber de una salida, en un solo objeto.
        public class Rendicion
        {
            public int Pax { get; set; }
            public int Guias { get; set; } = 1;

            public decimal CobroWamani { get; set; }
            public decimal CobroCanuto { get; set; }
            public decimal PagoWamani  { get; set; }   // del pozo comun
            public decimal PagoCanuto  { get; set; }
            public decimal FueraWamani { get; set; }   // lo que absorbe cada uno
            public decimal FueraCanuto { get; set; }

            public decimal Vendido { get; set; }       // lo que se vendio (cobrado o no)
            public decimal Teorico { get; set; }       // costo segun la plantilla

            // CUANTOS GUIAS MANDARIA LA REGLA (uno cada 6) con esta gente, y lo que
            // costaria la plantilla con ESOS guias. No es lo mismo que Teorico: ese
            // usa los guias que tiene cargados la salida. La diferencia entre los
            // dos es justamente el error que hay que poder ver en Teorica vs real.
            public int GuiasRegla { get; set; } = 1;
            public decimal TeoricoRegla { get; set; }
            public bool GuiasFueraDeRegla => Guias != GuiasRegla;
            public decimal Cargado { get; set; }       // costo segun el operativo
            public decimal SinPagar { get; set; }      // del operativo
            public decimal FaltaCobrar { get; set; }

            // LO QUE ENTRO DE MAS. Si a una reserva le cobraron mas de lo que vale
            // (un cero de mas en una sena), esa plata ESTA en la caja pero NO es
            // ganancia: hay que devolverla. Hasta que se arregle no entra ni en la
            // ganancia ni en el 50 % de Canuto, asi nadie le promete a Canuto la
            // mitad de un error de tipeo. La caja si la cuenta, porque el billete
            // esta: lo unico que queda afuera es el reparto.
            public decimal ExcedenteWamani { get; set; }
            public decimal ExcedenteCanuto { get; set; }
            public decimal Excedente => ExcedenteWamani + ExcedenteCanuto;
            public bool HayExcedente => Excedente > 0.5m;

            public decimal Ingresos => (CobroWamani - ExcedenteWamani)
                                     + (CobroCanuto - ExcedenteCanuto);
            public decimal Gastos   => PagoWamani + PagoCanuto;
            public decimal Ganancia => Ingresos - Gastos;
            public decimal CadaUno  => Ganancia / 2m;

            // Lo que tiene cada uno en la mano de esta salida, sin contar la plata
            // que entro de mas (esa es del cliente, no de los dos socios).
            public decimal ManoWamani => CobroWamani - ExcedenteWamani - PagoWamani;
            public decimal ManoCanuto => CobroCanuto - ExcedenteCanuto - PagoCanuto;

            // La rendicion: lo que Canuto le tiene que pasar a Wamani.
            // Negativo = Wamani le tiene que pasar a Canuto.
            public decimal Ajuste => CadaUno - ManoWamani;

            // Lo que termina quedando cada uno, ya descontado lo que absorbio
            public decimal FinalWamani => CadaUno - FueraWamani;
            public decimal FinalCanuto => CadaUno - FueraCanuto;

            public decimal GananciaTeorica => Vendido - Teorico;
        }

        public static Rendicion Calcular(
            TravTravesia travesia,
            TravFecha fecha,
            IEnumerable<TravReserva> reservas,
            IEnumerable<TravPago> pagos,
            IEnumerable<TravGasto> gastos,
            IEnumerable<TravExtra> extras,
            IEnumerable<TravCosto> plantilla)
        {
            var r = new Rendicion();
            var lasReservas = reservas.ToList();
            var losGastos   = gastos.OrderBy(g => g.Orden).ToList();

            r.Pax = lasReservas.Sum(x => x.Pax);

            // CUANTOS GUIAS VAN LO DICE LA REGLA: uno cada 6 pasajeros, minimo 1.
            // Con 6 personas va UNO; recien con 7 entra el segundo. La salida ya no
            // arrastra un numero propio: antes seis de las nueve salidas estaban
            // cargadas con 2 guias y cero pasajeros, y eso inflaba el costo.
            // Si en una salida puntual hace falta otra cosa se tilda a mano
            // (GuiasManual) y manda ese numero hasta que se vuelva a la regla.
            r.Guias = fecha.GuiasManual ? Math.Max(0, fecha.Guias) : GuiasSugeridos(r.Pax);

            // Lo vendido y lo cobrado
            foreach (var res in lasReservas)
            {
                r.Vendido += res.Total;
                var suyos = pagos.Where(p => p.ReservaId == res.Id)
                                 .OrderBy(p => p.Fecha).ThenBy(p => p.Id).ToList();
                foreach (var p in suyos)
                {
                    if (p.Quien == Socio.Canuto) r.CobroCanuto += p.Monto;
                    else r.CobroWamani += p.Monto;
                }

                var cobrado = suyos.Sum(p => p.Monto);
                r.FaltaCobrar += Math.Max(0m, res.Total - cobrado);

                // LO QUE ENTRO DE MAS en esta reserva. Se le carga al ultimo cobro
                // y hacia atras, que es donde estuvo el error, para saber en que
                // cuenta quedo esa plata. Solo cuenta si la reserva tiene precio:
                // una reserva en cero es una travesia sin precio cargado, no un
                // cobro de mas.
                if (res.Total > 0 && cobrado > res.Total)
                {
                    var resto = cobrado - res.Total;
                    for (var k = suyos.Count - 1; k >= 0 && resto > 0; k--)
                    {
                        if (suyos[k].Monto <= 0) continue;
                        var parte = Math.Min(resto, suyos[k].Monto);
                        if (suyos[k].Quien == Socio.Canuto) r.ExcedenteCanuto += parte;
                        else r.ExcedenteWamani += parte;
                        resto -= parte;
                    }
                }
            }

            // Lo gastado del operativo
            foreach (var g in losGastos)
            {
                r.Cargado  += Total(g, r.Pax, r.Guias);
                r.SinPagar += Pendiente(g, r.Pax, r.Guias);

                var plata = Pagado(g, r.Pax, r.Guias);
                if (plata <= 0) continue;

                if (g.FueraDelReparto)
                {
                    if (g.Paga == Socio.Canuto) r.FueraCanuto += plata; else r.FueraWamani += plata;
                }
                else
                {
                    if (g.Paga == Socio.Canuto) r.PagoCanuto += plata; else r.PagoWamani += plata;
                }
            }

            // Los extras de esta salida
            foreach (var e in extras)
            {
                if (e.Tipo == "Ingreso")
                {
                    if (e.Quien == Socio.Canuto) r.CobroCanuto += e.Monto; else r.CobroWamani += e.Monto;
                }
                else if (e.Reparto)
                {
                    if (e.Quien == Socio.Canuto) r.PagoCanuto += e.Monto; else r.PagoWamani += e.Monto;
                }
                else
                {
                    if (e.Quien == Socio.Canuto) r.FueraCanuto += e.Monto; else r.FueraWamani += e.Monto;
                }
            }

            // El costo teorico: la plantilla, con esta cantidad de gente y SIN NADA
            // LIBERADO. Es contra lo que se compara el real, y la diferencia tiene
            // nombre: los guias que liberaron.
            var laPlantilla = plantilla.ToList();
            decimal PlantillaCon(int guias) => laPlantilla.Sum(c =>
                Total(new TravCosto { Base = c.Base, Precio = c.Precio,
                                      Cuantos = c.Cuantos, Dias = c.Dias, Liberados = 0 },
                      r.Pax, guias));

            r.Teorico      = PlantillaCon(r.Guias);
            r.GuiasRegla   = GuiasSugeridos(r.Pax);
            r.TeoricoRegla = PlantillaCon(r.GuiasRegla);

            return r;
        }

        // ---------- EL CONJUNTO ----------

        public class Globales
        {
            public decimal CobroWamani { get; set; }
            public decimal CobroCanuto { get; set; }
            public decimal PagoWamani  { get; set; }
            public decimal PagoCanuto  { get; set; }
            public decimal FueraWamani { get; set; }
            public decimal FueraCanuto { get; set; }
            public decimal Liquidado   { get; set; }   // lo que ya cambio de mano
            public decimal Comprometido { get; set; }  // cerrado y todavia sin pagar
            public decimal GananciaCerrada { get; set; }  // el 50% de cada uno, ya firme
            public decimal GananciaAbierta { get; set; }  // el 50% todavia no cerrado
            public decimal FaltaCobrar { get; set; }
            public decimal SinPagar { get; set; }

            // Lo que tiene cada uno en la mano, hoy
            public decimal CajaWamani => CobroWamani - (PagoWamani + FueraWamani) + Liquidado;
            public decimal CajaCanuto => CobroCanuto - (PagoCanuto + FueraCanuto) - Liquidado;
            public decimal CajaTotal  => CajaWamani + CajaCanuto;

            public decimal GastoWamani => PagoWamani + FueraWamani;
            public decimal GastoCanuto => PagoCanuto + FueraCanuto;
            public decimal CobroTotal  => CobroWamani + CobroCanuto;
            public decimal GastoTotal  => GastoWamani + GastoCanuto;
        }

        public static Globales Sumar(IEnumerable<(TravFecha fecha, Rendicion rend)> salidas,
                                     IEnumerable<TravExtra> extrasSueltos,
                                     IEnumerable<TravLiquidacion> liquidaciones)
        {
            var g = new Globales();

            foreach (var (fecha, r) in salidas)
            {
                g.CobroWamani += r.CobroWamani; g.CobroCanuto += r.CobroCanuto;
                g.PagoWamani  += r.PagoWamani;  g.PagoCanuto  += r.PagoCanuto;
                g.FueraWamani += r.FueraWamani; g.FueraCanuto += r.FueraCanuto;
                g.FaltaCobrar += r.FaltaCobrar; g.SinPagar    += r.SinPagar;

                if (fecha.EstaCerrada) g.GananciaCerrada += fecha.RendCadaUno;
                else                   g.GananciaAbierta += r.CadaUno;

                // Cerrada pero no liquidada: la rendicion esta prometida y no pagada
                if (fecha.Estado == TravFecha.Cerrada) g.Comprometido += fecha.RendAjuste;
            }

            // Los extras que no son de ninguna salida
            foreach (var e in extrasSueltos)
            {
                if (e.Tipo == "Ingreso")
                {
                    if (e.Quien == Socio.Canuto) g.CobroCanuto += e.Monto; else g.CobroWamani += e.Monto;
                }
                else if (e.Reparto)
                {
                    if (e.Quien == Socio.Canuto) g.PagoCanuto += e.Monto; else g.PagoWamani += e.Monto;
                }
                else
                {
                    if (e.Quien == Socio.Canuto) g.FueraCanuto += e.Monto; else g.FueraWamani += e.Monto;
                }
            }

            g.Liquidado = liquidaciones.Sum(l => l.Monto);
            return g;
        }

        // Como se dice una rendicion en castellano, sin signos ni tecnicismos.
        public static string ComoSeDice(decimal ajuste)
        {
            if (Math.Abs(ajuste) < 1m) return "Estan a mano";
            return ajuste > 0
                ? "Canuto le pasa a Wamani"
                : "Wamani le pasa a Canuto";
        }
    }
}
