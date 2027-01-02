using System;
using Avalonia.Input;

namespace HandsLiftedApp.Core.Controls;

/// <summary>
/// A design dragged from the gallery. It has a format of its own, so that the file, text and slide drop handlers
/// ignore it.
/// </summary>
public sealed record DesignDragData(Guid ThemeId)
{
    public static readonly DataFormat<DesignDragData> Format =
        DataFormat.CreateInProcessFormat<DesignDragData>("application/x-handslifted-design");
}
