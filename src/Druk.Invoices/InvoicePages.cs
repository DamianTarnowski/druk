namespace Druk;

/// <summary>Sets a checked invoice for people to read. Everything on the page comes from the same data as the XML.</summary>
internal sealed class InvoicePages(InvoiceResult.Done done, InvoiceLook look)
{
    private readonly Invoice _invoice = done.Invoice;
    private readonly InvoiceTotals _totals = done.Totals;
    private readonly InvoiceLabels _labels = look.Labels;
    private static readonly TextStyle Small = new() { Size = 8 }, Quiet = new() { Size = 8, Colour = Colour.Grey(95) };
    private static readonly Colour Pale = Colour.Grey(246), Thin = Colour.Grey(210);

    private string Title => _invoice.Kind switch { InvoiceKind.Correction => _labels.Correction, InvoiceKind.CreditNote => _labels.CreditNote, _ => _labels.Invoice };

    public Document Document(FontFamily font) => new()
    {
        Font = font,
        Title = $"{Title} {Clean(_invoice.Number)}",
        Author = Clean(_invoice.Seller.Name),
        Language = _labels.Language,
        Style = new() { Size = 9 },
        Gap = 16,
        Attachments = [done.Attachment with { Description = _labels.Data }],
        Body = Blocks(),
        Page = new()
        {
            Margins = Units.Mm(18),
            Footer = new Row(
                new Paragraph($"{Title} {Clean(_invoice.Number)} · {Clean(_invoice.Seller.Name)}") { Style = Quiet, MaxLines = 1 },
                new RowItem(new Paragraph($"{_labels.Page} ", new PageNumber(), "/", new PageCount()) { Align = Align.Right, Style = Quiet }, 70)) { Gap = 12 },
        },
    };

    public IReadOnlyList<Block> Blocks()
    {
        var title = new Column(new Heading(1, Title) { Style = new() { Size = 22, Colour = look.Accent } }, new Paragraph(Clean(_invoice.Number)!) { Style = new() { Size = 12, Bold = true } }) { Gap = 2 };
        List<Block> body = [look.Logo is null ? title : new Row(title, new RowItem(look.Logo, look.LogoWidth)) { Gap = 24 }, Sides(), Lines()];
        var payment = Payment();
        body.Add(Sums() with { KeepWithNext = payment is not null }); // the amount and the account stand on one page
        if (Mentions() is { Count: > 0 } mentions) body.Add(new Column(mentions) { Gap = 3, KeepWithNext = payment is not null });
        if (payment is not null) body.Add(payment);
        if (_invoice.Notes.Select(Clean).OfType<string>().Select(note => new Paragraph(note)).ToArray() is { Length: > 0 } notes) body.Add(new Column(notes) { Gap = 4 });
        if (Clean(_invoice.Seller.LegalNotice) is { } notice) body.Add(new Paragraph(notice) { Style = Quiet });
        return Fixed<Block>.Of(body);
    }

    private static string? Clean(string? text) => Words.Clean(text);

    private Paragraph Label(string text) => new(text) { Style = new() { Size = 8, Bold = true, Colour = look.Accent }, KeepWithNext = true };

    /// <summary>Seller, buyer and what the invoice is about, side by side.</summary>
    private Row Sides()
    {
        var details = new List<TableRow>();
        void Say(string label, string? value)
        {
            if (value is not null) details.Add(new(new Cell(new Paragraph(label) { Style = Quiet }), new Cell(new Paragraph(value))));
        }
        Say(_labels.Issued, _labels.Date(_invoice.Issued));
        if (_invoice.Delivered is { } delivered) Say(_labels.Delivered, _labels.Date(delivered));
        if (_invoice.Period is { } period) Say(_labels.Period, Between(period));
        if (_invoice.Due is { } due) Say(_labels.Due, _labels.Date(due));
        Say(_labels.CustomerNumber, Clean(_invoice.Buyer.Number));
        Say(_labels.SupplierNumber, Clean(_invoice.Seller.Number));
        Say(_labels.BuyerReference, Clean(_invoice.BuyerReference));
        Say(_labels.Order, Clean(_invoice.OrderNumber));
        Say(_labels.Contract, Clean(_invoice.ContractNumber));
        foreach (var one in _invoice.Earlier) Say(_labels.Earlier, Clean(one.Number) + (one.Issued is { } day ? $", {_labels.Date(day)}" : ""));

        var buyer = Party(_labels.Buyer, _invoice.Buyer);
        if (_invoice.DeliveredTo is { } place)
        {
            buyer.Add(Label(_labels.DeliveredTo) with { SpaceBefore = 8 });
            if (Clean(place.Name) is { } name) buyer.Add(new Paragraph(name) { Style = TextStyle.Strong });
            buyer.Add(Address(place.Address));
        }
        const double Least = 90; // so that a long address of e-mail is divided and does not leave the others with a strip
        return new(new RowItem(new Column(Party(_labels.Seller, _invoice.Seller)) { Gap = 1.5 }, Width.Share().AtLeast(Least)), new RowItem(new Column(buyer) { Gap = 1.5 }, Width.Share().AtLeast(Least)),
            new RowItem(new Table(Width.Auto, Width.Share()) { Rows = details, Padding = new(0, 0, 8, 2.5) }, Width.Share(1.15).AtLeast(Least))) { Gap = 18 };
    }

    private List<Block> Party(string role, InvoiceParty party)
    {
        List<Block> blocks = [Label(role), new Paragraph(Clean(party.Name)!) { Style = TextStyle.Strong }, Address(party.Address)];
        void Say(string label, string? value)
        {
            if (value is not null) blocks.Add(new Paragraph(label + "\u00A0" + value) { Style = Small });
        }
        Say(_labels.VatNumber, Clean(party.VatNumber));
        Say(_labels.TaxNumber, Clean(party.TaxNumber));
        Say(_labels.RegistrationNumber, Clean(party.RegistrationNumber));
        if (party.Contact is { } person)
            foreach (var one in (string?[])[person.Name, person.Phone, person.Email])
                if (Clean(one) is { } said) blocks.Add(new Paragraph(said) { Style = Small });
        return blocks;
    }

    private static Paragraph Address(InvoiceAddress address)
    {
        var city = string.Join(' ', new[] { Clean(address.PostCode), Clean(address.City) }.OfType<string>());
        return new(string.Join('\n', new[] { Clean(address.Street), Clean(address.SecondLine), city.Length > 0 ? $"{city}, {address.Country}" : address.Country, Clean(address.Region) }.OfType<string>()));
    }

    private string Between(InvoicePeriod period) => $"{_labels.Date(period.From)} – {_labels.Date(period.To)}";

    private string Money(decimal value) => _labels.Money(value, _invoice.Currency);

    private string Rate(Vat vat) => vat switch
    {
        Vat.Exempt => _labels.Exempt,
        Vat.ReverseCharge => _labels.ReverseCharge,
        Vat.OutOfScope => "–",
        _ => _labels.Percent(vat.Rate),
    };

    private Table Lines()
    {
        var soFar = new decimal[_invoice.Lines.Count + 1]; // kept, because the bottom of a page is asked for more than once
        for (var i = 0; i < _invoice.Lines.Count; i++) soFar[i + 1] = soFar[i] + _totals.LineNets[i];
        var units = _invoice.Lines.Any(line => _labels.UnitName(line.Unit).Length > 0) ? 1 : 0;
        TableColumn number = new(Width.Auto, Align.Right) { LineUpAt = _labels.DecimalMark };
        return new([new(Width.Auto, Align.Right), new(Width.Share()) { NamesRows = true }, number, .. Enumerable.Repeat(new TableColumn(Width.Auto), units), number, new(Width.Auto, Align.Right), number])
        {
            Id = "invoice-lines",
            Header = [new("", _labels.Item, new Cell(_labels.Quantity) { Columns = 1 + units, Align = units > 0 ? Align.Centre : Align.Right }, $"{_labels.Price}, {_invoice.Currency}", _labels.Vat, $"{_labels.Net}, {_invoice.Currency}")],
            HeaderStyle = new() { Bold = true, Size = 8 },
            HeaderLine = new(1, look.Accent),
            RowLine = new(0.5, Thin),
            BottomLine = new(1, look.Accent),
            Padding = new(4, 4),
            Footer = part => part.IsLast ? [] : [new(new Cell(_labels.CarriedForward) { Columns = 5 + units, Align = Align.Right }, _labels.Number(soFar[part.End], 2))],
            FooterLine = new(1, look.Accent),
            Rows = [.. _invoice.Lines.Select((line, i) => new TableRow([$"{i + 1}", Item(line), _labels.Number(line.Quantity, 0), .. Enumerable.Repeat<Cell>(_labels.UnitName(line.Unit), units),
                _labels.Number(line.Price, 2) + (line.PriceFor == 1 ? "" : $"\u00A0/\u00A0{_labels.Number(line.PriceFor, 0)}"), Rate(line.Vat), _labels.Number(_totals.LineNets[i], 2)]))],
        };
    }

    private Block Item(InvoiceLine line)
    {
        List<Block> more = [];
        void Say(string? text)
        {
            if (text is not null) more.Add(new Paragraph(text) { Style = Quiet });
        }
        Say(Clean(line.Description));
        var numbers = string.Join(" · ", new[] { Named(_labels.ItemNumber, line.ItemNumber), Named(_labels.BuyerItemNumber, line.BuyerItemNumber), Named("GTIN", line.Gtin) }.OfType<string>());
        if (numbers.Length > 0) Say(numbers);
        if (line.Period is { } period) Say(Between(period));
        Say(Clean(line.Note));
        foreach (var one in line.Discounts) Say(Adjustment(one, -one.Amount));
        foreach (var one in line.Surcharges) Say(Adjustment(one, one.Amount));
        var name = new Paragraph(Clean(line.Name)!);
        return more.Count == 0 ? name : new Column([name, .. more]) { Gap = 1 };
    }

    private static string? Named(string label, string? value) => Clean(value) is { } text ? $"{label}\u00A0{text}" : null;

    private string Reason(InvoiceAdjustment one) => Clean(one.Reason) + (one.Percent is { } percent ? $" ({_labels.Percent(percent)})" : "");

    private string Adjustment(InvoiceAdjustment one, decimal amount) => $"{Reason(one)}: {Money(amount)}";

    /// <summary>The sums, with the VAT of every rate beside them where there are several.</summary>
    private Row Sums()
    {
        var rows = new List<TableRow>();
        void Say(string label, decimal value, bool strong = false) => rows.Add(new(label, _labels.Number(value, 2)) { Style = strong ? TextStyle.Strong : null });
        if (_invoice.Discounts.Count + _invoice.Surcharges.Count > 0) Say(_labels.Sum, _totals.Lines);
        foreach (var one in _invoice.Discounts) Say(Reason(one), -one.Amount);
        foreach (var one in _invoice.Surcharges) Say(Reason(one), one.Amount);
        Say(_labels.Net, _totals.Net);
        Say(_totals.Vat is [{ Vat: Vat.Standard only }] ? $"{_labels.Vat} {_labels.Percent(only.Percent)}" : _labels.Vat, _totals.Tax);
        Say(_labels.Gross, _totals.Gross, true);
        if (_totals.Paid != 0) Say(_labels.Paid, -_totals.Paid);

        var refund = _invoice.Kind == InvoiceKind.CreditNote ? _totals.ToPay >= 0 : _totals.ToPay < 0; // a credit note below zero is for the buyer to pay
        var amount = Math.Abs(_totals.ToPay);
        var words = new Column(new Paragraph(refund ? _labels.ToRefund : _labels.ToPay) { Style = TextStyle.Strong });
        if (!refund && _invoice.Due is { } due) words = new(words, new Paragraph($"{_labels.Due} {_labels.Date(due)}") { Style = Quiet });
        var sums = new Column(
            new Table(Width.Share(), new(Width.Auto, Align.Right)) { Rows = rows, Padding = new(8, 2.5) },
            new Frame(new Row(words, new RowItem(new Paragraph(Money(amount)) { Align = Align.Right, Style = new() { Size = 14, Bold = true, Colour = look.Accent } }, Width.Auto)) { Gap = 8, Align = VerticalAlign.Middle })
            { Id = "invoice-to-pay", Background = Pale, LeftBar = new(3, look.Accent), Padding = new(8, 7) }) { Gap = 4 };

        Block left = _totals.Vat.Count < 2 ? new Spacer(0) : new Table(Width.Share(), new(Width.Auto, Align.Right), new(Width.Auto, Align.Right))
        {
            Header = [new(_labels.Rate, _labels.Net, _labels.Vat)],
            HeaderStyle = new() { Bold = true },
            HeaderLine = new(0.5, Thin),
            Style = Small,
            Padding = new(4, 2.5),
            Rows = [.. _totals.Vat.Select(one => new TableRow(Rate(one.Vat), _labels.Number(one.Net, 2), _labels.Number(one.Tax, 2)))],
        };
        return new(new RowItem(left, Width.Share()), new RowItem(sums, Width.Share(1.25))) { Id = "invoice-sums", Gap = 30, KeepTogether = true, LinesBefore = 2 };
    }

    /// <summary>Why there is no VAT, which the law wants said in words.</summary>
    private List<Block> Mentions() =>
    [
        .. _totals.Vat.Select(one => one.Vat switch
        {
            Vat.Exempt exempt => $"{_labels.Vat} {_labels.Exempt}: {Clean(exempt.Reason)}",
            Vat.ReverseCharge => _labels.ReverseChargeNote,
            Vat.WithinEU => _labels.WithinEUNote,
            Vat.Export => _labels.ExportNote,
            Vat.OutOfScope outside => Clean(outside.Reason) ?? _labels.OutOfScopeNote,
            _ => null,
        }).OfType<string>().Select(text => new Paragraph(text)),
    ];

    private Block? Payment()
    {
        List<Block> said = [];
        void Say(string label, string? value)
        {
            if (value is not null) said.Add(new Paragraph(new Text(label + "\u00A0", new() { Colour = Quiet.Colour }), value));
        }
        switch (_invoice.Payment)
        {
            case InvoicePayment.Transfer transfer:
                said.Add(new Paragraph(new Text("IBAN\u00A0", new() { Colour = Quiet.Colour }), new Text(Spaced(transfer.Iban), TextStyle.Strong)));
                Say("BIC", Clean(transfer.Bic));
                Say(_labels.Holder, Clean(transfer.Holder) ?? Clean(_invoice.Seller.Name));
                Say(_labels.Reference, Clean(transfer.Reference) ?? Clean(_invoice.Number));
                break;
            case InvoicePayment.DirectDebit debit:
                said.Add(new Paragraph(_labels.DirectDebit.Replace("{iban}", Spaced(debit.Iban)).Replace("{mandate}", Clean(debit.Mandate)).Replace("{creditor}", Clean(debit.CreditorId))));
                break;
            case InvoicePayment.Card card:
                said.Add(new Paragraph(_labels.Card.Replace("{digits}", card.LastDigits)));
                break;
            case InvoicePayment.Cash:
                said.Add(new Paragraph(_labels.Cash));
                break;
        }
        if (Clean(_invoice.Terms) is { } terms) said.Add(new Paragraph(terms));
        foreach (var one in _invoice.EarlyPayments)
        {
            var last = DateOnly.FromDayNumber(Math.Min(_invoice.Issued.DayNumber + one.Days, DateOnly.MaxValue.DayNumber));
            said.Add(new Paragraph(_labels.EarlyPayment.Replace("{percent}", _labels.Percent(one.Percent)).Replace("{date}", _labels.Date(last))));
        }
        if (said.Count == 0) return null;
        var text = new Column([Label(_labels.Payment), .. said]) { Gap = 2 };
        // The paper around the code is its quiet zone: it stands at the margin, and there is more room beside, above and below it than four of its modules.
        return look.ShowPaymentCode && done.PaymentCode is { } code
            ? new Row(new RowItem(new QrCode(code) { Size = 85, QuietZone = 0, Correction = TransferCode.Correction(code), Description = _labels.PaymentCode }, 85), text) { Id = "invoice-payment", Gap = 16, KeepTogether = true, Align = VerticalAlign.Middle }
            : text with { Id = "invoice-payment", KeepTogether = true };
    }

    /// <summary>An IBAN in groups of four, as it is printed.</summary>
    private static string Spaced(string iban) => string.Join('\u00A0', InvoiceCodes.Tight(iban).Chunk(4).Select(part => new string(part)));
}
