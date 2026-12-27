using System;
using System.Collections.Generic;
using System.Linq;
using Wamani.Reservas.Data;
using Wamani.Reservas.Models;

namespace Wamani.Reservas.Pages.Travesias;

// COMPROMISOS: la plata de las travesías que todavía no se movió.
public class CompromisosModel : TravBase
{
    public CompromisosModel(AppDbContext db) : base(db) { }

    public class Pendiente
    {
        public DateTime Fecha { get; set; }
        public string Concepto { get; set; } = "";
        public bool Entra { get; set; }
        public decimal Monto { get; set; }
        public string Quien { get; set; } = "—";
        public string Estado { get; set; } = TravFecha.Abierta;
    }

    public List<Pendiente> Lista { get; set; } = new();
    public decimal ACobrar { get; set; }
    public decimal APagar { get; set; }

    // LO QUE TODAVIA NO SE DEBE. Una salida sin una sola persona anotada no es un
    // compromiso: si no se vende no se hace, y no hay que pagarle nada a nadie.
    // Su previsto se muestra aparte, como referencia, y NO entra en la proyeccion.
    public decimal PrevistoSinVender { get; set; }
    public int SalidasSinVender { get; set; }

    // La rendición entre los dos NO mueve el total: es plata que cambia de mano
    // adentro de la misma caja. Por eso no entra en "va a entrar" ni "va a salir".
    public decimal EnCaja => Totales.CajaTotal;
    public decimal Proyeccion => EnCaja + ACobrar - APagar;

    public void OnGet()
    {
        CargarTodo();
        foreach (var f in Fechas)
        {
            var r = R(f.Id);
            var t = Trav(f.TravesiaId).Nombre;

            if (r.FaltaCobrar > 0)
            {
                ACobrar += r.FaltaCobrar;
                Lista.Add(new Pendiente
                {
                    Fecha = f.Fecha, Concepto = "Saldos de pasajeros · " + t,
                    Entra = true, Monto = r.FaltaCobrar, Estado = f.Estado
                });
            }
            if (r.SinPagar > 0)
            {
                // Sin nadie anotado todavia no se le debe un peso a nadie: va al
                // aparte, no a la proyeccion.
                if (r.Pax <= 0)
                {
                    PrevistoSinVender += r.SinPagar;
                    SalidasSinVender++;
                }
                else
                {
                    APagar += r.SinPagar;
                    Lista.Add(new Pendiente
                    {
                        Fecha = f.Fecha, Concepto = "Proveedores y gastos sin pagar · " + t,
                        Entra = false, Monto = r.SinPagar, Estado = f.Estado
                    });
                }
            }
            if (f.Estado == TravFecha.Cerrada && Math.Abs(f.RendAjuste) > 1m)
            {
                Lista.Add(new Pendiente
                {
                    Fecha = f.Fecha, Concepto = "Rendición con Canuto · " + t,
                    Entra = f.RendAjuste > 0, Monto = Math.Abs(f.RendAjuste),
                    Quien = f.RendAjuste > 0 ? "Canuto paga" : "Wamani paga",
                    Estado = f.Estado
                });
            }
        }
        Lista = Lista.OrderBy(x => x.Fecha).ToList();
    }
}
