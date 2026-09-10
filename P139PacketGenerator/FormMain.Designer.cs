namespace P139PacketGenerator
{
    partial class FormMain
    {
        /// <summary>
        ///  Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        ///  Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        ///  Required method for Designer support - do not modify
        ///  the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            components = new System.ComponentModel.Container();
            comboMessageType = new ComboBox();
            comboSeverity = new ComboBox();
            label1 = new Label();
            label2 = new Label();
            checkedListStatusFlags = new CheckedListBox();
            label3 = new Label();
            numLatitude = new NumericUpDown();
            numLongitude = new NumericUpDown();
            numSpeedMph = new NumericUpDown();
            numHeading = new NumericUpDown();
            numSessionId = new NumericUpDown();
            numRadius = new NumericUpDown();
            numDuration = new NumericUpDown();
            txtHost = new TextBox();
            txtLog = new TextBox();
            label4 = new Label();
            label5 = new Label();
            label6 = new Label();
            label7 = new Label();
            label8 = new Label();
            label9 = new Label();
            label10 = new Label();
            label11 = new Label();
            label12 = new Label();
            btnSendOnce = new Button();
            btnStartBurst = new Button();
            btnStartMovement = new Button();
            btnStopMovement = new Button();
            btnStopBurst = new Button();
            button6 = new Button();
            burstTimer = new System.Windows.Forms.Timer(components);
            movementTimer = new System.Windows.Forms.Timer(components);
            numReserved = new NumericUpDown();
            numPort = new NumericUpDown();
            numBurstIntervalSeconds = new NumericUpDown();
            label13 = new Label();
            label14 = new Label();
            label15 = new Label();
            ((System.ComponentModel.ISupportInitialize)numLatitude).BeginInit();
            ((System.ComponentModel.ISupportInitialize)numLongitude).BeginInit();
            ((System.ComponentModel.ISupportInitialize)numSpeedMph).BeginInit();
            ((System.ComponentModel.ISupportInitialize)numHeading).BeginInit();
            ((System.ComponentModel.ISupportInitialize)numSessionId).BeginInit();
            ((System.ComponentModel.ISupportInitialize)numRadius).BeginInit();
            ((System.ComponentModel.ISupportInitialize)numDuration).BeginInit();
            ((System.ComponentModel.ISupportInitialize)numReserved).BeginInit();
            ((System.ComponentModel.ISupportInitialize)numPort).BeginInit();
            ((System.ComponentModel.ISupportInitialize)numBurstIntervalSeconds).BeginInit();
            SuspendLayout();
            // 
            // comboMessageType
            // 
            comboMessageType.FormattingEnabled = true;
            comboMessageType.Location = new Point(91, 156);
            comboMessageType.Name = "comboMessageType";
            comboMessageType.Size = new Size(121, 23);
            comboMessageType.TabIndex = 0;
            // 
            // comboSeverity
            // 
            comboSeverity.FormattingEnabled = true;
            comboSeverity.Location = new Point(91, 199);
            comboSeverity.Name = "comboSeverity";
            comboSeverity.Size = new Size(121, 23);
            comboSeverity.TabIndex = 1;
            // 
            // label1
            // 
            label1.AutoSize = true;
            label1.Location = new Point(16, 164);
            label1.Name = "label1";
            label1.Size = new Size(57, 15);
            label1.TabIndex = 2;
            label1.Text = "Msg Type";
            // 
            // label2
            // 
            label2.AutoSize = true;
            label2.Location = new Point(16, 202);
            label2.Name = "label2";
            label2.Size = new Size(48, 15);
            label2.TabIndex = 3;
            label2.Text = "Severity";
            // 
            // checkedListStatusFlags
            // 
            checkedListStatusFlags.FormattingEnabled = true;
            checkedListStatusFlags.Location = new Point(91, 254);
            checkedListStatusFlags.Name = "checkedListStatusFlags";
            checkedListStatusFlags.Size = new Size(156, 94);
            checkedListStatusFlags.TabIndex = 4;
            // 
            // label3
            // 
            label3.AutoSize = true;
            label3.Location = new Point(16, 254);
            label3.Name = "label3";
            label3.Size = new Size(69, 15);
            label3.TabIndex = 5;
            label3.Text = "Status Flags";
            // 
            // numLatitude
            // 
            numLatitude.Location = new Point(393, 142);
            numLatitude.Name = "numLatitude";
            numLatitude.Size = new Size(120, 23);
            numLatitude.TabIndex = 6;
            // 
            // numLongitude
            // 
            numLongitude.Location = new Point(393, 185);
            numLongitude.Name = "numLongitude";
            numLongitude.Size = new Size(120, 23);
            numLongitude.TabIndex = 7;
            // 
            // numSpeedMph
            // 
            numSpeedMph.Location = new Point(393, 233);
            numSpeedMph.Name = "numSpeedMph";
            numSpeedMph.Size = new Size(120, 23);
            numSpeedMph.TabIndex = 8;
            // 
            // numHeading
            // 
            numHeading.Location = new Point(393, 280);
            numHeading.Name = "numHeading";
            numHeading.Size = new Size(120, 23);
            numHeading.TabIndex = 9;
            // 
            // numSessionId
            // 
            numSessionId.Location = new Point(393, 335);
            numSessionId.Name = "numSessionId";
            numSessionId.Size = new Size(120, 23);
            numSessionId.TabIndex = 10;
            // 
            // numRadius
            // 
            numRadius.Location = new Point(393, 380);
            numRadius.Name = "numRadius";
            numRadius.Size = new Size(120, 23);
            numRadius.TabIndex = 11;
            // 
            // numDuration
            // 
            numDuration.Location = new Point(393, 432);
            numDuration.Name = "numDuration";
            numDuration.Size = new Size(120, 23);
            numDuration.TabIndex = 12;
            // 
            // txtHost
            // 
            txtHost.Location = new Point(142, 81);
            txtHost.Name = "txtHost";
            txtHost.Size = new Size(117, 23);
            txtHost.TabIndex = 13;
            // 
            // txtLog
            // 
            txtLog.Location = new Point(334, 81);
            txtLog.Multiline = true;
            txtLog.Name = "txtLog";
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.Size = new Size(301, 42);
            txtLog.TabIndex = 14;
            // 
            // label4
            // 
            label4.AutoSize = true;
            label4.Location = new Point(84, 84);
            label4.Name = "label4";
            label4.Size = new Size(52, 15);
            label4.TabIndex = 15;
            label4.Text = "Target IP";
            // 
            // label5
            // 
            label5.AutoSize = true;
            label5.Location = new Point(265, 84);
            label5.Name = "label5";
            label5.Size = new Size(63, 15);
            label5.TabIndex = 16;
            label5.Text = "log output";
            // 
            // label6
            // 
            label6.AutoSize = true;
            label6.Location = new Point(312, 144);
            label6.Name = "label6";
            label6.Size = new Size(50, 15);
            label6.TabIndex = 17;
            label6.Text = "Latitude";
            // 
            // label7
            // 
            label7.AutoSize = true;
            label7.Location = new Point(308, 187);
            label7.Name = "label7";
            label7.Size = new Size(61, 15);
            label7.TabIndex = 18;
            label7.Text = "Longitude";
            // 
            // label8
            // 
            label8.AutoSize = true;
            label8.Location = new Point(312, 235);
            label8.Name = "label8";
            label8.Size = new Size(39, 15);
            label8.TabIndex = 19;
            label8.Text = "Speed";
            // 
            // label9
            // 
            label9.AutoSize = true;
            label9.Location = new Point(310, 282);
            label9.Name = "label9";
            label9.Size = new Size(52, 15);
            label9.TabIndex = 20;
            label9.Text = "Heading";
            // 
            // label10
            // 
            label10.AutoSize = true;
            label10.Location = new Point(310, 337);
            label10.Name = "label10";
            label10.Size = new Size(60, 15);
            label10.TabIndex = 21;
            label10.Text = "Session ID";
            // 
            // label11
            // 
            label11.AutoSize = true;
            label11.Location = new Point(309, 382);
            label11.Name = "label11";
            label11.Size = new Size(42, 15);
            label11.TabIndex = 22;
            label11.Text = "Radius";
            // 
            // label12
            // 
            label12.AutoSize = true;
            label12.Location = new Point(308, 434);
            label12.Name = "label12";
            label12.Size = new Size(53, 15);
            label12.TabIndex = 23;
            label12.Text = "Duration";
            // 
            // btnSendOnce
            // 
            btnSendOnce.Location = new Point(608, 130);
            btnSendOnce.Name = "btnSendOnce";
            btnSendOnce.Size = new Size(142, 32);
            btnSendOnce.TabIndex = 24;
            btnSendOnce.Text = "Send Once";
            btnSendOnce.UseVisualStyleBackColor = true;
            // 
            // btnStartBurst
            // 
            btnStartBurst.Location = new Point(608, 173);
            btnStartBurst.Name = "btnStartBurst";
            btnStartBurst.Size = new Size(142, 32);
            btnStartBurst.TabIndex = 25;
            btnStartBurst.Text = "Start Burst";
            btnStartBurst.UseVisualStyleBackColor = true;
            // 
            // btnStartMovement
            // 
            btnStartMovement.Location = new Point(608, 218);
            btnStartMovement.Name = "btnStartMovement";
            btnStartMovement.Size = new Size(142, 32);
            btnStartMovement.TabIndex = 26;
            btnStartMovement.Text = "Start Movement";
            btnStartMovement.UseVisualStyleBackColor = true;
            // 
            // btnStopMovement
            // 
            btnStopMovement.Location = new Point(762, 218);
            btnStopMovement.Name = "btnStopMovement";
            btnStopMovement.Size = new Size(142, 32);
            btnStopMovement.TabIndex = 27;
            btnStopMovement.Text = "Stop Movement";
            btnStopMovement.UseVisualStyleBackColor = true;
            // 
            // btnStopBurst
            // 
            btnStopBurst.Location = new Point(762, 173);
            btnStopBurst.Name = "btnStopBurst";
            btnStopBurst.Size = new Size(142, 32);
            btnStopBurst.TabIndex = 28;
            btnStopBurst.Text = "Stop Burst";
            btnStopBurst.UseVisualStyleBackColor = true;
            // 
            // button6
            // 
            button6.Location = new Point(608, 371);
            button6.Name = "button6";
            button6.Size = new Size(142, 32);
            button6.TabIndex = 29;
            button6.Text = "button6";
            button6.UseVisualStyleBackColor = true;
            // 
            // numReserved
            // 
            numReserved.Location = new Point(393, 479);
            numReserved.Name = "numReserved";
            numReserved.Size = new Size(120, 23);
            numReserved.TabIndex = 30;
            // 
            // numPort
            // 
            numPort.Location = new Point(393, 523);
            numPort.Maximum = new decimal(new int[] { 15000, 0, 0, 0 });
            numPort.Name = "numPort";
            numPort.Size = new Size(120, 23);
            numPort.TabIndex = 31;
            // 
            // numBurstIntervalSeconds
            // 
            numBurstIntervalSeconds.Location = new Point(393, 567);
            numBurstIntervalSeconds.Name = "numBurstIntervalSeconds";
            numBurstIntervalSeconds.Size = new Size(120, 23);
            numBurstIntervalSeconds.TabIndex = 32;
            // 
            // label13
            // 
            label13.AutoSize = true;
            label13.Location = new Point(309, 481);
            label13.Name = "label13";
            label13.Size = new Size(54, 15);
            label13.TabIndex = 33;
            label13.Text = "Reserved";
            // 
            // label14
            // 
            label14.AutoSize = true;
            label14.Location = new Point(312, 525);
            label14.Name = "label14";
            label14.Size = new Size(29, 15);
            label14.TabIndex = 34;
            label14.Text = "Port";
            // 
            // label15
            // 
            label15.AutoSize = true;
            label15.Location = new Point(306, 567);
            label15.Name = "label15";
            label15.Size = new Size(75, 15);
            label15.TabIndex = 35;
            label15.Text = "Burst value #";
            // 
            // FormMain
            // 
            AutoScaleDimensions = new SizeF(7F, 15F);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(916, 634);
            Controls.Add(label15);
            Controls.Add(label14);
            Controls.Add(label13);
            Controls.Add(numBurstIntervalSeconds);
            Controls.Add(numPort);
            Controls.Add(numReserved);
            Controls.Add(button6);
            Controls.Add(btnStopBurst);
            Controls.Add(btnStopMovement);
            Controls.Add(btnStartMovement);
            Controls.Add(btnStartBurst);
            Controls.Add(btnSendOnce);
            Controls.Add(label12);
            Controls.Add(label11);
            Controls.Add(label10);
            Controls.Add(label9);
            Controls.Add(label8);
            Controls.Add(label7);
            Controls.Add(label6);
            Controls.Add(label5);
            Controls.Add(label4);
            Controls.Add(txtLog);
            Controls.Add(txtHost);
            Controls.Add(numDuration);
            Controls.Add(numRadius);
            Controls.Add(numSessionId);
            Controls.Add(numHeading);
            Controls.Add(numSpeedMph);
            Controls.Add(numLongitude);
            Controls.Add(numLatitude);
            Controls.Add(label3);
            Controls.Add(checkedListStatusFlags);
            Controls.Add(label2);
            Controls.Add(label1);
            Controls.Add(comboSeverity);
            Controls.Add(comboMessageType);
            Name = "FormMain";
            Text = "Form1";
            ((System.ComponentModel.ISupportInitialize)numLatitude).EndInit();
            ((System.ComponentModel.ISupportInitialize)numLongitude).EndInit();
            ((System.ComponentModel.ISupportInitialize)numSpeedMph).EndInit();
            ((System.ComponentModel.ISupportInitialize)numHeading).EndInit();
            ((System.ComponentModel.ISupportInitialize)numSessionId).EndInit();
            ((System.ComponentModel.ISupportInitialize)numRadius).EndInit();
            ((System.ComponentModel.ISupportInitialize)numDuration).EndInit();
            ((System.ComponentModel.ISupportInitialize)numReserved).EndInit();
            ((System.ComponentModel.ISupportInitialize)numPort).EndInit();
            ((System.ComponentModel.ISupportInitialize)numBurstIntervalSeconds).EndInit();
            ResumeLayout(false);
            PerformLayout();
        }

        #endregion

        private ComboBox comboMessageType;
        private ComboBox comboSeverity;
        private Label label1;
        private Label label2;
        private CheckedListBox checkedListStatusFlags;
        private Label label3;
        private NumericUpDown numLatitude;
        private NumericUpDown numLongitude;
        private NumericUpDown numSpeedMph;
        private NumericUpDown numHeading;
        private NumericUpDown numSessionId;
        private NumericUpDown numRadius;
        private NumericUpDown numDuration;
        private TextBox txtHost;
        private TextBox txtLog;
        private Label label4;
        private Label label5;
        private Label label6;
        private Label label7;
        private Label label8;
        private Label label9;
        private Label label10;
        private Label label11;
        private Label label12;
        private Button btnSendOnce;
        private Button btnStartBurst;
        private Button btnStartMovement;
        private Button btnStopMovement;
        private Button btnStopBurst;
        private Button button6;
        private System.Windows.Forms.Timer burstTimer;
        private System.Windows.Forms.Timer movementTimer;
        private NumericUpDown numReserved;
        private NumericUpDown numPort;
        private NumericUpDown numBurstIntervalSeconds;
        private Label label13;
        private Label label14;
        private Label label15;
    }
}
