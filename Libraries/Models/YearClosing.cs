namespace Models
{
    /// <summary>
    /// A trading year that was closed. The trades up to <see cref="LastDay"/> belong to it, those after it to the next
    /// year: the one after the latest closed year is the current one.
    /// </summary>
    public class YearClosing
    {
        public int Id { get; set; }

        public int Year { get; set; }

        public DateOnly LastDay { get; set; }
    }
}
