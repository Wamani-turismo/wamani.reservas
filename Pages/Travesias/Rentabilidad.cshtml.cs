using Wamani.Reservas.Data;

namespace Wamani.Reservas.Pages.Travesias;

public class RentabilidadModel : TravBase
{
    public RentabilidadModel(AppDbContext db) : base(db) { }
    public void OnGet() => CargarTodo();
}
