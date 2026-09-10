using System.Windows.Forms;

namespace P139PacketGenerator
{
    public partial class FormMain : Form
    {
        private readonly UdpSender _sender = new UdpSender();
        private MovementSimulator _sim;
        private string _targetHost = "127.0.0.1";
        private int _targetPort = 13900;
        public FormMain()
        {
            InitializeComponent();
            InitControls();
        }

        private void InitControls()
        {
            btnSendOnce.Click += btnSendOnce_Click;

            comboMessageType.DataSource = Enum.GetValues(typeof(MessageType));
            comboSeverity.DataSource = Enum.GetValues(typeof(Severity));
            txtHost.Text = _targetHost;
            numPort.Value = _targetPort;

            movementTimer.Interval = 3000;
            movementTimer.Tick += MovementTimer_Tick;

            burstTimer.Tick += BurstTimer_Tick;
        }

        private void MovementTimer_Tick(object sender, EventArgs e)
        {
            if (_sim == null) return;
            _sim.Step(3.0);
            numLatitude.Value = (decimal)_sim.Latitude;
            numLongitude.Value = (decimal)_sim.Longitude;
        }
        private void BurstTimer_Tick(object sender, EventArgs e)
        {
            SendPacket();
        }

        private void btnSendOnce_Click(object sender, EventArgs e)
        {
            SendPacket();
        }

        private void SendPacket()
        {
            var input = new P139PacketInput
            {
                MessageType = (MessageType)comboMessageType.SelectedItem,
                SessionId = (uint)numSessionId.Value,
                Latitude = (double)numLatitude.Value,
                Longitude = (double)numLongitude.Value,
                StatusFlags = CollectStatusFlags(),
                Severity = (byte?)((Severity)comboSeverity.SelectedItem),
                RadiusMeters = (ushort)numRadius.Value,
                DurationMinutes = (short)numDuration.Value,
                Reserved = (byte)numReserved.Value
            };

            var bytes = P139Encoder.EncodePacketV2(input);

            _targetHost = txtHost.Text;
            _targetPort = (int)numPort.Value;

            _sender.Send(bytes, _targetHost, _targetPort);

            string hex = BitConverter.ToString(bytes).Replace("-", "");
            txtLog.AppendText("Sent " + bytes.Length + "-byte packet: " + hex + Environment.NewLine);
        }

        //        txtLog.AppendText(
        //          $"Sent {bytes.Length}-byte packet: {BitConverter.ToString(bytes).Replace(\"-\", \"\")}{Environment.NewLine}");
        //}

        private ushort CollectStatusFlags()
        {
            ushort flags = 0;
            foreach (var item in checkedListStatusFlags.CheckedItems)
            {
                flags |= (ushort)(StatusFlags)item;
            }
            return flags;
        }

        private void btnStartMovement_Click(object sender, EventArgs e)
        {
            _sim = new MovementSimulator(
                (double)numLatitude.Value,
                (double)numLongitude.Value,
                (double)numSpeedMph.Value,
                (double)numHeading.Value
            );
            movementTimer.Start();
        }

        private void btnStopMovement_Click(object sender, EventArgs e)
        {
            movementTimer.Stop();
        }

        private void btnStartBurst_Click(object sender, EventArgs e)
        {
            burstTimer.Interval = (int)(numBurstIntervalSeconds.Value * 1000);
            burstTimer.Start();
        }

        private void btnStopBurst_Click(object sender, EventArgs e)
        {
            burstTimer.Stop();
        }
    }
}