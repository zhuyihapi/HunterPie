using HunterPie.Core.Scan.Service;
using HunterPie.UI.Diagnostics;

namespace HunterPie.Features.Scan.Service;

internal sealed class ScanService() : ScanLoop(elapsed => PerformanceLog.Current.RecordScan(elapsed)), IControllableScanService;
