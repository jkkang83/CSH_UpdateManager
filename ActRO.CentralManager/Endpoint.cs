using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using ActRO.Monitoring;

namespace ActRO.CentralManager
{
    [DataContract]
    internal sealed class Endpoint
    {
        [DataMember(IsRequired = true)] public string Site;
        [DataMember(IsRequired = true)] public string Pc;
        [DataMember(IsRequired = true)] public string Share;
        internal void Validate()
        {
            Site = (Site ?? "").Trim();
            if (Site.Length < 1 || Site.Length > 60) throw new ArgumentException("Site/설비 이름은 1~60자입니다.");
            Pc = MonitoringFiles.ValidateMachine(Pc);
            Share = MonitoringFiles.ValidateShare(Share);
        }
        internal string Key { get { return MonitoringFiles.StatusPath(Share, Pc); } }
    }

    internal sealed class MonitorResult
    {
        public string Connection, Version, State, Detail, ReportTime, DeployState, DeployId, TargetVersion, DeployDetail, RunResult;
        public bool? AutoRun;
        internal static MonitorResult Failure(string connection, string detail)
        { return new MonitorResult { Connection = connection, Version = "-", State = "-", Detail = detail, ReportTime = "-", DeployState = "-" }; }

        internal static MonitorResult FromStatus(PcStatus status, string expectedPc, DateTime now)
        {
            DateTime reported;
            if (status == null || status.Schema != 1 || !string.Equals(status.Pc, expectedPc, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(status.SwVersion) || status.SwVersion.Length > 100 || status.State == null ||
                !new HashSet<string>{"Busy","RecoveryRequired","Ready","Running","Missing","Ambiguous","확인 중"}.Contains(status.State) ||
                !DateTime.TryParseExact(status.Utc, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out reported) ||
                reported.Kind != DateTimeKind.Utc)
                return Failure("Invalid", "상태 형식 또는 PC 이름 불일치");
            double age = (now - reported).TotalSeconds;
            if (age < -15) return Failure("Clock error", "PC 시간 차이 확인");
            if (age > 20) return Failure("Stale", "20초 이상 상태 보고 없음 (Launcher/네트워크 확인)");
            bool validDeployment = DeploymentFiles.ValidId(status.DeployId) &&
                new HashSet<string>{"Pending","WaitingReady","Receiving","AwaitingApproval","Stopping","Applying","Completed","Failed","Cancelled","Interrupted","CheckRequired"}.Contains(status.DeployResult);
            return new MonitorResult { Connection = "Online", Version = status.SwVersion, State = status.State,
                DeployState = validDeployment ? status.DeployResult : "-",
                DeployId = validDeployment ? status.DeployId : null, AutoRun = status.AutoRun,
                TargetVersion = validDeployment ? status.TargetVersion : null,
                DeployDetail = validDeployment ? status.DeployDetail : null,
                RunResult = validDeployment && new HashSet<string>{"NotRequested","Starting","Started","RunFailed","RunCheckRequired"}.Contains(status.RunResult) ? status.RunResult : null,
                ReportTime = reported.ToLocalTime().ToString("HH:mm:ss"), Detail = "수신 " + Math.Max(0, (int)age) + "초 전" +
                    (status.AutoUpdate.HasValue ? (status.AutoUpdate.Value ? " / Auto ON" : " / Auto OFF") : "") +
                    (status.AutoRun.HasValue ? (status.AutoRun.Value ? " / Run ON" : " / Run OFF") : "") +
                    (validDeployment ? " / " + status.DeployId.Substring(0,8) : "") };
        }

        internal static MonitorResult Read(Endpoint endpoint)
        {
            try
            {
                var status = MonitoringFiles.Read<PcStatus>(endpoint.Key, MonitoringFiles.MaxBytes);
                return FromStatus(status, endpoint.Pc, DateTime.UtcNow);
            }
            catch (FileNotFoundException) { return Failure("No report", "상태 파일 없음 / Launcher 설정 확인"); }
            catch (DirectoryNotFoundException) { return Failure("Unreachable", "공유 경로 확인"); }
            catch (UnauthorizedAccessException) { return Failure("Denied", "공유/NTFS 읽기 권한 확인"); }
            catch (SerializationException) { return Failure("Invalid", "상태 파일 JSON 오류"); }
            catch (InvalidDataException) { return Failure("Invalid", "상태 파일 크기 오류"); }
            catch (IOException) { return Failure("Unreachable", "공유 연결 또는 파일 읽기 실패"); }
            catch (Exception ex) { return Failure("Error", ex.GetType().Name); }
        }
    }
}
