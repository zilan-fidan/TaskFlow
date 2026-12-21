using TaskFlow.Application.Common;

namespace TaskFlow.Infrastructure.Tests.Common;

/// <summary>
/// Konumlar MoveWorkItemRequest sözleşmesine göre doğrulanır: hedef konum, taşınan görev çıkarıldıktan sonraki
/// ekleme indeksidir. Beklenen değerler, aynı listeyi çıkar/ekle ile simüle eden <see cref="Simulate"/> ile
/// de karşılaştırılır.
/// </summary>
public class KanbanPositionCalculatorTests
{
    // Aynı sütun, 4 görev: [A0, A1, A2, A3]
    [Theory]
    [InlineData(0, 0, 0)] // kendi üstüne (önüne) bırakma: değişiklik yok
    [InlineData(0, 1, 0)] // kendi altına (arkasına) bırakma: değişiklik yok
    [InlineData(0, 2, 1)] // A0, A1'in arkasına: [A1, A0, A2, A3]
    [InlineData(0, 4, 3)] // A0 en sona
    [InlineData(1, 3, 2)] // aşağı taşıma: A1, A2'nin arkasına
    [InlineData(3, 0, 0)] // A3 en başa
    [InlineData(3, 2, 2)] // yukarı taşıma: A3, A2'nin önüne
    [InlineData(2, 1, 1)] // yukarı taşıma: A2, A1'in önüne
    [InlineData(3, 4, 3)] // son görev en sona: değişiklik yok
    public void FromDropIndex_SameColumn_ReturnsPositionAfterRemoval(int source, int drop, int expected)
    {
        var position = KanbanPositionCalculator.FromDropIndex(sameColumn: true, source, drop, targetColumnCount: 4);

        Assert.Equal(expected, position);
        Assert.Equal(Simulate(4, source, drop), position);
    }

    [Theory]
    [InlineData(0, 0)] // en başa
    [InlineData(2, 2)] // ortaya
    [InlineData(3, 3)] // en sona (taşınan görev hedefte olmadığından count kadar)
    public void FromDropIndex_OtherColumn_UsesDropIndexAsIs(int drop, int expected)
    {
        var position = KanbanPositionCalculator.FromDropIndex(sameColumn: false, sourceIndex: 5, drop, targetColumnCount: 3);

        Assert.Equal(expected, position);
    }

    [Fact]
    public void FromDropIndex_EmptyTargetColumn_ReturnsZero()
    {
        var position = KanbanPositionCalculator.FromDropIndex(sameColumn: false, sourceIndex: 0, dropIndex: 0, targetColumnCount: 0);

        Assert.Equal(0, position);
    }

    [Theory]
    [InlineData(true, 1, -3, 3, 0)]
    [InlineData(true, 1, 99, 3, 2)]
    [InlineData(false, 0, -1, 3, 0)]
    [InlineData(false, 0, 99, 3, 3)]
    [InlineData(false, 0, 7, 0, 0)]
    public void FromDropIndex_OutOfRangeDropIndex_IsClamped(bool sameColumn, int source, int drop, int count, int expected)
    {
        Assert.Equal(expected, KanbanPositionCalculator.FromDropIndex(sameColumn, source, drop, count));
    }

    [Fact]
    public void FromDropIndex_SingleItemColumn_AlwaysZero()
    {
        Assert.Equal(0, KanbanPositionCalculator.FromDropIndex(true, 0, 0, 1));
        Assert.Equal(0, KanbanPositionCalculator.FromDropIndex(true, 0, 1, 1));
    }

    [Theory]
    [InlineData(-1, 0, 3)]
    [InlineData(0, 0, -1)]
    public void FromDropIndex_NegativeArguments_Throw(int source, int drop, int count)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => KanbanPositionCalculator.FromDropIndex(false, source, drop, count));
    }

    [Fact]
    public void FromDropIndex_SameColumnSourceOutsideColumn_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => KanbanPositionCalculator.FromDropIndex(true, 3, 0, 3));
    }

    [Theory]
    [InlineData(0, 3, null)]
    [InlineData(1, 3, 0)]
    [InlineData(2, 3, 1)]
    public void MoveUp_ReturnsPreviousPositionOrNullAtTop(int source, int count, int? expected)
    {
        Assert.Equal(expected, KanbanPositionCalculator.MoveUp(source, count));
    }

    [Theory]
    [InlineData(0, 3, 1)]
    [InlineData(1, 3, 2)]
    [InlineData(2, 3, null)]
    [InlineData(0, 1, null)]
    public void MoveDown_ReturnsNextPositionOrNullAtBottom(int source, int count, int? expected)
    {
        var position = KanbanPositionCalculator.MoveDown(source, count);

        Assert.Equal(expected, position);
        if (position is { } p)
        {
            // Bir alt sıraya taşıma, sonraki görevin arkasına bırakmayla aynıdır.
            Assert.Equal(Simulate(count, source, source + 2), p);
        }
    }

    [Theory]
    [InlineData(3, 3)]  // indeks sütun dışında
    [InlineData(-1, 3)] // negatif indeks
    [InlineData(0, 0)]  // boş sütun
    public void MoveUpDown_SourceOutsideColumn_Throws(int source, int count)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => KanbanPositionCalculator.MoveUp(source, count));
        Assert.Throws<ArgumentOutOfRangeException>(() => KanbanPositionCalculator.MoveDown(source, count));
    }

    [Theory]
    [InlineData(false, 0, 0)] // boş sütunun sonu = başı
    [InlineData(false, 4, 4)]
    [InlineData(true, 4, 3)]  // aynı sütunda taşınan görev sayılmaz
    [InlineData(true, 1, 0)]
    public void ToEnd_ReturnsLastInsertIndex(bool sameColumn, int count, int expected)
    {
        Assert.Equal(expected, KanbanPositionCalculator.ToEnd(sameColumn, count));
    }

    [Fact]
    public void ToEnd_SameColumnWithoutItems_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => KanbanPositionCalculator.ToEnd(true, 0));
    }

    [Theory]
    [InlineData(true, 2, 2, true)]
    [InlineData(true, 2, 1, false)]
    [InlineData(false, 2, 2, false)] // sütun değişikliği her zaman taşımadır
    public void IsNoOp_OnlyForSamePositionInSameColumn(bool sameColumn, int source, int target, bool expected)
    {
        Assert.Equal(expected, KanbanPositionCalculator.IsNoOp(sameColumn, source, target));
    }

    /// <summary>
    /// Bağımsız model: görevi listeden çıkarmadan önce işaretlenen ekleme noktasına bir belirteç koyar,
    /// görevi çıkarır ve belirtecin indeksini döndürür.
    /// </summary>
    private static int Simulate(int count, int source, int dropIndex)
    {
        var items = Enumerable.Range(0, count).Select(i => $"A{i}").ToList();
        items.Insert(Math.Clamp(dropIndex, 0, count), "|");
        items.Remove($"A{source}");
        return items.IndexOf("|");
    }
}
