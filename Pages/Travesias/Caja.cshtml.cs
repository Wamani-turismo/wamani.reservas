using System;
using System.Collections.Generic;
using System.Linq;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;
using Wamani.Reservas.Services;

namespace Wamani.Reservas.Pages.Travesias;

// LA CAJA DE LAS TRAVESÍAS.
//
// Acá adentro vive toda la plata de las tres travesías y nada más que eso.
// NO toca la caja de Wamani: ni sus gastos, ni sus ingresos extra, ni su arqueo.
// Cada movimiento dice por qué cuenta pasó, así los dos ven lo mismo.
public class CajaModel : TravBase
{
    public CajaModel(AppDbContext db) : base(db) { }

    public class Movimiento
    {
        public DateTime Dia { get; set; }
        public bool SinDia { get; set; }
        public string Concepto { get; set; } = "";
        public string Salida { get; set; } = "";
        public decimal Monto { get; set; }     // positivo entra, negativo sale
        public string Quien { get; set; } = Socio.Wamani;
        public string Marca { get; set; } = "";
    }

    public List<Movimiento> Movimientos { get; set; } = new();

    public void OnGet()
    {
        CargarTodo();

        foreach (var f in Fechas)
        {
            var t = Trav(f.TravesiaId).Nombre;
            var c = R(f.Id);

            // Lo que entró de los pasajeros
            foreach (var res in Reservas.Where(x => x.FechaId == f.Id))
                foreach (var p in Pagos.Where(x => x.ReservaId == res.Id))
                    Movimientos.Add(new Movimiento
                    {
                        Dia = p.Fecha, Concepto = $"{p.Tipo} de {res.Titular}",
                        Salida = t, Monto = p.Monto, Quien = p.Quien
                    });

            // Lo que salió del operativo
            foreach (var g in Gastos.Where(x => x.FechaId == f.Id))
            {
                var plata = TravCalc.Pagado(g, c.Pax, c.Guias);
                if (plata <= 0) continue;
                var dia = g.FechaSaldo ?? g.FechaSena;
                Movimientos.Add(new Movimiento
                {
                    Dia = dia ?? f.Fecha, SinDia = dia == null,
                    Concepto = g.Nombre, Salida = t, Monto = -plata, Quien = g.Paga,
                    Marca = g.FueraDelReparto ? "fuera del reparto" : ""
                });
            }

            // Los extras de esa salida
            foreach (var e in Extras.Where(x => x.FechaId == f.Id))
                Movimientos.Add(new Movimiento
                {
                    Dia = e.Fecha, Concepto = e.Concepto, Salida = t,
                    Monto = e.Tipo == "Ingreso" ? e.Monto : -e.Monto,
                    Quien = e.Quien, Marca = e.Reparto ? "" : "fuera del reparto"
                });
        }

        // Los extras que no son de ninguna salida
        foreach (var e in Extras.Where(x => x.FechaId == null))
            Movimientos.Add(new Movimiento
            {
                Dia = e.Fecha, Concepto = e.Concepto, Salida = "Sin salida",
                Monto = e.Tipo == "Ingreso" ? e.Monto : -e.Monto,
                Quien = e.Quien, Marca = e.Reparto ? "" : "fuera del reparto"
            });

        // Las rendiciones ya pagadas: la plata que cambió de mano entre los dos.
        //
        // VAN LAS DOS PATAS, una por cuenta. Una rendición no mueve el total de la
        // caja: entra de un lado y sale del otro. Antes se escribía una sola línea,
        // la de Wamani, y entonces la lista de abajo no cerraba contra las tarjetas
        // de arriba — quedaba corta justo por todo lo liquidado, que es el número
        // con el que se cuadra contra el banco.
        foreach (var l in Liquidaciones)
        {
            var f = Fechas.FirstOrDefault(x => x.Id == l.FechaId);
            var nombre = "Rendición con Canuto · " + (f == null ? "" : Trav(f.TravesiaId).Nombre);
            Movimientos.Add(new Movimiento
            {
                Dia = l.Fecha, Concepto = nombre,
                Salida = "—", Monto = l.Monto, Quien = Socio.Wamani, Marca = "rendición"
            });
            Movimientos.Add(new Movimiento
            {
                Dia = l.Fecha, Concepto = nombre,
                Salida = "—", Monto = -l.Monto, Quien = Socio.Canuto, Marca = "rendición"
            });
        }

        Movimientos = Movimientos.OrderBy(m => m.Dia).ToList();
    }
}
