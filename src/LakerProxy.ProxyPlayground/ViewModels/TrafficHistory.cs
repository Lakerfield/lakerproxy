using System;
using System.Collections.Generic;

namespace LakerProxy.ProxyPlayground.ViewModels
{
  /// <summary>
  /// One traffic poll reduced to the server wide rates shown in the charts
  /// </summary>
  public class TrafficSample
  {
    public DateTime Time { get; init; }
    public double BytesInPerSecond { get; init; }
    public double BytesOutPerSecond { get; init; }
    public double RequestsPerSecond { get; init; }
    public double Connections { get; init; }
  }

  /// <summary>
  /// The last few minutes of traffic samples, oldest first, for the charts under the
  /// websites grid. Filled and read on the UI thread only.
  /// </summary>
  public class TrafficHistory
  {
    public const int DefaultCapacity = 180;

    private readonly List<TrafficSample> _samples = new List<TrafficSample>();

    public TrafficHistory(int capacity = DefaultCapacity)
    {
      Capacity = capacity;
    }

    /// <summary>
    /// Number of samples the window holds; at one poll per second this is the window in seconds
    /// </summary>
    public int Capacity { get; }

    public IReadOnlyList<TrafficSample> Samples => _samples;

    public event EventHandler Changed;

    public void Add(TrafficSample sample)
    {
      _samples.Add(sample);
      if (_samples.Count > Capacity)
        _samples.RemoveRange(0, _samples.Count - Capacity);
      Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
      if (_samples.Count == 0)
        return;
      _samples.Clear();
      Changed?.Invoke(this, EventArgs.Empty);
    }
  }
}
