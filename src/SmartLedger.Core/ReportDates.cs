namespace SmartLedger.Core;

/// <summary>Dates that move along with the calendar.  For a report about one day, only the last date counts.</summary>
public enum ReportDates { Fixed, ThisMonth, LastMonth, ThisQuarter, LastQuarter, ThisYearToDate, ThisYear, LastYear, Everything }

public static class ReportPeriods
{
    public static (DateOnly From, DateOnly To) Resolve(ReportDates dates, DateOnly today, int yearStartMonth, DateOnly booksBegin)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        var sinceStart = (today.Month - yearStartMonth + 12) % 12;
        var (quarter, year) = (month.AddMonths(-(sinceStart % 3)), month.AddMonths(-sinceStart));
        static (DateOnly, DateOnly) Months(DateOnly first, int count) => (first, first.AddMonths(count).AddDays(-1));
        return dates switch
        {
            ReportDates.ThisMonth => Months(month, 1),
            ReportDates.LastMonth => Months(month.AddMonths(-1), 1),
            ReportDates.ThisQuarter => Months(quarter, 3),
            ReportDates.LastQuarter => Months(quarter.AddMonths(-3), 3),
            ReportDates.ThisYearToDate => (year, today),
            ReportDates.ThisYear => Months(year, 12),
            ReportDates.LastYear => Months(year.AddYears(-1), 12),
            ReportDates.Everything => (booksBegin < today ? booksBegin : today, today),
            _ => throw new LedgerException("Choose the report's dates."),
        };
    }
}
