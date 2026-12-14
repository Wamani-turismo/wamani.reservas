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

        // Cuantas unidades lleva esta fila. Aca es donde entra "me lo liberaron":
        // cada guia liberado resta una unidad, y solo en las filas que lo permiten.
        public static int Cantidad(TravGasto g, int pax, int guias)
        {
            var libres = g.Liberable ? g.LiberadosCuenta : 0;
            return g.Base switch
            {
                BaseCosto.Pax      => pax,
                BaseCosto.PaxGuias => Math.Max(0, pax + guias - libres),
                BaseCosto.Guias    => Math.Max(0, guias - libres),
                BaseCosto.Vehiculo => Math.Max(0, g.Cuantos),
                BaseCosto.Equipo   => Math.Max(0, g.Cuantos),
                _ => 1
            };
        }

        // La misma cuenta sobre la plantilla, para el costo teorico.
        public static int Cantidad(TravCosto c, int pax, int guias)
            => Cantidad(DesdePlantilla(c, 0), pax, guias);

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

        // Cuando una fila lleva vehiculos, cuantos harian falta de verdad.
        // Es un aviso, nunca cambia el numero cargado: la cantidad la deciden ellos.
        public static int VehiculosSugeridos(int pax, int guias, int capacidad)
            => capacidad <= 0 ? 0 : Math.Max(1, (int)Math.Ceiling((pax + guias) / (double)capacidad));

        // Copia una fila de la plantilla al operativo de una salida.
        public static TravGasto DesdePlantilla(TravCosto c, int fechaId) => new TravGasto
        {
            FechaId    = fechaId,
            Nombre     = c.Nombre,
            Grupo      = c.Grupo,
            Base       = c.Base,
            Precio     = c.Precio,
            Cuantos    = c.Cuantos,
            Dias       = c.Dias,
            Liberable  = c.Liberable,
            EsGuia     = c.EsGuia,
            Nota       = c.Nota,
            AConfirmar = c.AConfirmar,
            Orden      = c.Orden,
            Paga       = Socio.Wamani
        };

        // ---------- UNA SALIDA ----------

        // Todo lo que hay que saber de una salida, en un solo objeto.
        public class Rendicion
        {
            public int Pax { get; set; }
            public int Guias { get; set; } = 2;

            public decimal CobroWamani { get; set; }
            public decimal CobroCanuto { get; set; }
            public decimal PagoWamani  { get; set; }   // del pozo comun
            public decimal PagoCanuto  { get; set; }
            public decimal FueraWamani { get; set; }   // lo que absorbe cada uno
            public decimal FueraCanuto { get; set; }

            public decimal Vendido { get; set; }       // lo que se vendio (cobrado o no)
            public decimal Teorico { get; set; }       // costo segun la plantilla
            public decimal Cargado { get; set; }       // costo segun el operativo
            public decimal SinPagar { get; set; }      // del operativo
            public decimal FaltaCobrar { get; set; }

            public decimal Ingresos => CobroWamani + CobroCanuto;
            public decimal Gastos   => PagoWamani + PagoCanuto;
            public decimal Ganancia => Ingresos - Gastos;
            public decimal CadaUno  => Ganancia / 2m;

            // Lo que tiene cada uno en la mano de esta salida
            public decimal ManoWamani => CobroWamani - PagoWamani;
            public decimal ManoCanuto => CobroCanuto - PagoCanuto;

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

            // Cuantos guias van: lo dice la fila de los guias del operativo. Si
            // todavia no hay operativo, lo dice la plantilla.
            var filaGuia = losGastos.FirstOrDefault(g => g.EsGuia);
            if (filaGuia != null) r.Guias = Math.Max(0, filaGuia.Cuantos);
            else
            {
                var pg = plantilla.FirstOrDefault(c => c.EsGuia);
                r.Guias = pg != null ? Math.Max(0, pg.Cuantos) : 2;
            }

            // Lo vendido y lo cobrado
            foreach (var res in lasReservas)
            {
                r.Vendido += res.Total;
                var suyos = pagos.Where(p => p.ReservaId == res.Id).ToList();
                foreach (var p in suyos)
                {
                    if (p.Quien == Socio.Canuto) r.CobroCanuto += p.Monto;
                    else r.CobroWamani += p.Monto;
                }
                r.FaltaCobrar += Math.Max(0m, res.Total - suyos.Sum(p => p.Monto));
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

            // El costo teorico: la plantilla, con esta cantidad de gente y sin
            // nada liberado. Es contra lo que se compara el real.
            r.Teorico = plantilla.Sum(c => Total(c, r.Pax, r.Guias));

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
