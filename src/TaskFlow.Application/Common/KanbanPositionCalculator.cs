namespace TaskFlow.Application.Common;

/// <summary>
/// Arayüzdeki bırakma/taşıma konumlarını <c>MoveWorkItemRequest.TargetPosition</c> sözleşmesine çevirir:
/// hedef konum sıfır tabanlıdır ve taşınan görev bulunduğu sütundan çıkarıldıktan sonraki ekleme indeksidir
/// (0 = en başa, hedef sütundaki taşınan görev hariç görev sayısı = en sona).
/// Yalnızca konum çevirisi yapar; geçerlilik ve kalıcı sıralama KanbanService'tedir.
/// </summary>
public static class KanbanPositionCalculator
{
    /// <summary>
    /// Sürüklenen görev hâlâ sütunundayken hesaplanmış bir ekleme indeksini (örneğin DevExpress TileView
    /// <c>BeforeItemDropEventArgs.TargetIndexInGroup</c>) servis konumuna çevirir.
    /// </summary>
    /// <param name="sameColumn">Görev aynı sütun içinde mi taşınıyor.</param>
    /// <param name="sourceIndex">Görevin kendi sütunundaki sıfır tabanlı indeksi.</param>
    /// <param name="dropIndex">Taşınan görev çıkarılmadan önceki listeye göre ekleme indeksi; sınır dışıysa kırpılır.</param>
    /// <param name="targetColumnCount">Hedef sütundaki şu anki görev sayısı (aynı sütunda taşınan görev dahil).</param>
    public static int FromDropIndex(bool sameColumn, int sourceIndex, int dropIndex, int targetColumnCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
        ArgumentOutOfRangeException.ThrowIfNegative(targetColumnCount);
        if (sameColumn)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sourceIndex, targetColumnCount);
        }

        var insertIndex = Math.Clamp(dropIndex, 0, targetColumnCount);

        // Aynı sütunda görevin altına bırakılırken, görev çıkarılınca sonraki öğeler bir yukarı kayar.
        if (sameColumn && insertIndex > sourceIndex)
        {
            insertIndex--;
        }

        return Math.Clamp(insertIndex, 0, MaxPosition(sameColumn, targetColumnCount));
    }

    /// <summary>Aynı sütunda bir üst sıraya taşıma konumu; görev zaten en üstteyse null.</summary>
    public static int? MoveUp(int sourceIndex, int columnCount)
    {
        ValidateSource(sourceIndex, columnCount);
        return sourceIndex == 0 ? null : sourceIndex - 1;
    }

    /// <summary>Aynı sütunda bir alt sıraya taşıma konumu; görev zaten en alttaysa null.</summary>
    public static int? MoveDown(int sourceIndex, int columnCount)
    {
        ValidateSource(sourceIndex, columnCount);
        return sourceIndex >= columnCount - 1 ? null : sourceIndex + 1;
    }

    /// <summary>Hedef sütunun sonuna taşıma konumu (aynı sütunda taşınan görev hariç sayı).</summary>
    public static int ToEnd(bool sameColumn, int targetColumnCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(targetColumnCount);
        if (sameColumn)
        {
            ArgumentOutOfRangeException.ThrowIfZero(targetColumnCount);
        }

        return MaxPosition(sameColumn, targetColumnCount);
    }

    /// <summary>Taşıma görevin yerini değiştirmiyorsa true (servis çağrısına gerek yoktur).</summary>
    public static bool IsNoOp(bool sameColumn, int sourceIndex, int targetPosition) =>
        sameColumn && sourceIndex == targetPosition;

    private static int MaxPosition(bool sameColumn, int targetColumnCount) =>
        sameColumn ? targetColumnCount - 1 : targetColumnCount;

    private static void ValidateSource(int sourceIndex, int columnCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(sourceIndex, columnCount);
    }
}
