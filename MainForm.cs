using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

/*
 * 
Foxwell-汽车胎压传感器及诊断专家

软件开发环境为Win11X64下VS2026社区版平台

Windows系统直接运行\bin\Debug\文件内的exe文件即可使用，也可以复制Debug下所有文件到其它电脑使用。

仅含ModbusTcp服务器端代码，四类寄存器各200个，方便大家参考。

此例程的亮点是全代码实现，不调用第三方的库；另外就是代码注释清晰，方便新手学习。

程序制作时用了AI优化，仅一天完成，测试了Win11和Win7系统下与Modscan32通信正常使用，但没有做全面的测试，若有问题请大家自行修复。

如果直接使用，请保留Foxwell信息，帮公司推广TPMS市场，感谢支持。

*/

namespace ModbusTcpServer
{
    public class ModbusServerForm : Form
    {
        // 新增：存储双击行的索引（核心修正）
        private int _doubleClickDataIndex = -1;

        // Modbus核心数据
        private bool[] coilData1x, discreteData2x;
        private ushort[] inputReg3x, holdReg4x;

        // 随机更新标记
        private bool[] coilRandomEnable, discreteRandomEnable, inputRandomEnable, holdRandomEnable;

        // 通讯配置
        private TcpListener tcpListener;
        private Thread listenThread;
        private System.Windows.Forms.Timer randomUpdateTimer;
        private bool isServerRunning;
        private int port = 502;
        private byte slaveAddress = 1;
        private TextBox txtPort, txtSlaveAddr;
        private Label lblLocalIPs;

        // 客户端管理
        private List<ClientInfo> connectedClients = new List<ClientInfo>();
        private DataGridView dgvClients;
        private RichTextBox rtbDataStream;
        private readonly object clientLock = new object();

        // 翻页配置
        private readonly int pageSize = 100, groupRowCount = 20;
        private int currentPage = 1;
        private readonly int totalPages = 2;

        // 数据表格
        private DataGridView dgvGroup1, dgvGroup2, dgvGroup3, dgvGroup4, dgvGroup5;
        private ComboBox cboDataType;
        private Label lblPageInfo;
        private Button btnPrevPage, btnNextPage, btnStart, btnStop, btnClearLog;

        // 容器控件
        private Panel pnlConfig, pnlData, pnlPage;
        private GroupBox pnlClient, pnlLog;

        // 颜色配置
        private readonly Color randomUpdateBackColor = Color.FromArgb(255, 240, 240);
        private readonly Color normalBackColor = Color.White;

        private Random random;

        // 客户端信息实体
        private class ClientInfo
        {
            public string ClientIP { get; set; }
            public int ClientPort { get; set; }
            public DateTime ConnectTime { get; set; }
            public string Status { get; set; }
            public int RequestCount { get; set; }
            public int ResponseCount { get; set; }
            public string LastFuncCode { get; set; }
            public string LastFuncDesc { get; set; }
            public int LastRequestDataCount { get; set; }
            public TcpClient TcpClient { get; set; }
        }

        // Modbus功能码说明字典
        private readonly Dictionary<byte, string> funcCodeDesc = new Dictionary<byte, string>
        {
            { 0x01, "读线圈状态" },
            { 0x02, "读离散输入状态" },
            { 0x03, "读保持寄存器" },
            { 0x04, "读输入寄存器" },
            { 0x05, "写单个线圈" },
            { 0x06, "写单个保持寄存器" },
            { 0x0F, "写多个线圈" },
            { 0x10, "写多个保持寄存器" },
            { 0x81, "读线圈状态(错误)" },
            { 0x82, "读离散输入状态(错误)" },
            { 0x83, "读保持寄存器(错误)" },
            { 0x84, "读输入寄存器(错误)" },
            { 0x85, "写单个线圈(错误)" },
            { 0x86, "写单个保持寄存器(错误)" },
            { 0x8F, "写多个线圈(错误)" },
            { 0x90, "写多个保持寄存器(错误)" }
        };

        public ModbusServerForm()
        {
            InitializeComponent();
            InitDataArrays();
            random = new Random();
            InitAllControls();
            InitLayout();

            this.Resize += Form_Resize;
            this.Shown += OnFormShown;
        }

        #region 基础初始化
        private void InitializeComponent()
        {
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(ModbusServerForm));
            this.SuspendLayout();
            // 
            // ModbusServerForm
            // 
            this.ClientSize = new System.Drawing.Size(1584, 1061);
            this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
            this.Name = "ModbusServerForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "Modbus TCP服务端 - Foxwell胎压传感器专家";
            this.ResumeLayout(false);

        }

        private void ModbusServerForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (isServerRunning) StopServer();
        }

        private void InitDataArrays()
        {
            coilData1x = new bool[200];
            discreteData2x = new bool[200];
            inputReg3x = new ushort[200];
            holdReg4x = new ushort[200];

            coilRandomEnable = new bool[200];
            discreteRandomEnable = new bool[200];
            inputRandomEnable = new bool[200];
            holdRandomEnable = new bool[200];
        }

        // 集中初始化所有控件并添加到容器
        private void InitAllControls()
        {
            // ========== 配置面板 ==========
            pnlConfig = new Panel { BorderStyle = BorderStyle.FixedSingle };
            this.Controls.Add(pnlConfig);

            // 端口标签和输入框 - 优化：加宽文本框+居中对齐+调整标签宽度
            Label lblPort = new Label
            {
                Name = "lblPort",
                Text = "监听端口：",
                Font = new Font("微软雅黑", 9F),
                Size = new Size(70, 25), // 固定标签宽度，避免挤压
                TextAlign = ContentAlignment.MiddleRight // 标签文字右对齐
            };
            pnlConfig.Controls.Add(lblPort);

            txtPort = new TextBox
            {
                Text = "502",
                Font = new Font("微软雅黑", 9F),
                Width = 90, // 加宽文本框，确保5位端口号完整显示
                TextAlign = HorizontalAlignment.Center, // 文本居中
                MaxLength = 5 // 限制端口输入长度（1-65535）
            };
            pnlConfig.Controls.Add(txtPort);

            // 从站地址标签和输入框 - 优化：加宽文本框+居中对齐+调整标签宽度
            Label lblSlaveAddr = new Label
            {
                Name = "lblSlaveAddr",
                Text = "从站地址：",
                Font = new Font("微软雅黑", 9F),
                Size = new Size(70, 25), // 固定标签宽度
                TextAlign = ContentAlignment.MiddleRight
            };
            pnlConfig.Controls.Add(lblSlaveAddr);

            txtSlaveAddr = new TextBox
            {
                Text = "1",
                Font = new Font("微软雅黑", 9F),
                Width = 90, // 加宽文本框，确保3位从站地址完整显示
                TextAlign = HorizontalAlignment.Center, // 文本居中
                MaxLength = 3 // 限制从站地址长度（1-247）
            };
            pnlConfig.Controls.Add(txtSlaveAddr);

            // 启动/停止按钮 - 优化：调整按钮宽度和间距
            btnStart = new Button
            {
                Text = "启动服务",
                Font = new Font("微软雅黑", 9F),
                Width = 100,
                Height = 25 // 统一按钮高度，和文本框对齐
            };
            btnStart.Click += BtnStart_Click;
            pnlConfig.Controls.Add(btnStart);

            btnStop = new Button
            {
                Text = "停止服务",
                Font = new Font("微软雅黑", 9F),
                Width = 100,
                Height = 25,
                Enabled = false
            };
            btnStop.Click += BtnStop_Click;
            pnlConfig.Controls.Add(btnStop);

            // 数据类型选择 - 优化：调整间距
            Label lblDataType = new Label
            {
                Name = "lblDataType",
                Text = "数据类型：",
                Font = new Font("微软雅黑", 9F),
                Size = new Size(70, 25),
                TextAlign = ContentAlignment.MiddleRight
            };
            pnlConfig.Controls.Add(lblDataType);

            cboDataType = new ComboBox
            {
                Name = "cboDataType",
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("微软雅黑", 9F),
                Width = 120,
                Height = 25,
                Items = { "1x 线圈", "2x 离散输入", "3x 输入寄存器", "4x 保持寄存器" }
            };
            cboDataType.SelectedIndex = 0;
            cboDataType.SelectedIndexChanged += CboDataType_SelectedIndexChanged;
            pnlConfig.Controls.Add(cboDataType);

            // 本机IP列表 - 优化：调整高度和换行显示
            lblLocalIPs = new Label
            {
                Name = "lblLocalIPs",
                Text = "本机IPv4地址：检测中...",
                Font = new Font("微软雅黑", 8.5F), // 稍小字体，避免换行过多
                ForeColor = Color.DarkBlue,
                AutoSize = false,
                Size = new Size(0, 35), // 高度自适应，宽度在Resize中设置
                TextAlign = ContentAlignment.MiddleLeft
            };
            pnlConfig.Controls.Add(lblLocalIPs);

            // ========== 数据面板 ==========
            pnlData = new Panel { BorderStyle = BorderStyle.FixedSingle };
            this.Controls.Add(pnlData);

            // 创建5组数据表格
            dgvGroup1 = CreateDataGridView();
            dgvGroup2 = CreateDataGridView();
            dgvGroup3 = CreateDataGridView();
            dgvGroup4 = CreateDataGridView();
            dgvGroup5 = CreateDataGridView();
            pnlData.Controls.AddRange(new Control[] { dgvGroup1, dgvGroup2, dgvGroup3, dgvGroup4, dgvGroup5 });

            // ========== 翻页面板 ==========
            pnlPage = new Panel { BorderStyle = BorderStyle.FixedSingle };
            this.Controls.Add(pnlPage);

            btnPrevPage = new Button { Name = "btnPrevPage", Text = "上一页", Font = new Font("微软雅黑", 9F), Width = 80 };
            btnPrevPage.Click += BtnPrevPage_Click;
            pnlPage.Controls.Add(btnPrevPage);

            lblPageInfo = new Label { Name = "lblPageInfo", Text = "第 1 页 / 共 2 页", Font = new Font("微软雅黑", 9F), TextAlign = ContentAlignment.MiddleCenter };
            pnlPage.Controls.Add(lblPageInfo);

            btnNextPage = new Button { Name = "btnNextPage", Text = "下一页", Font = new Font("微软雅黑", 9F), Width = 80 };
            btnNextPage.Click += BtnNextPage_Click;
            pnlPage.Controls.Add(btnNextPage);

            // ========== 客户端面板 ==========
            pnlClient = new GroupBox { Text = "客户端连接信息", Font = new Font("微软雅黑", 9F) };
            this.Controls.Add(pnlClient);

            dgvClients = new DataGridView
            {
                AutoGenerateColumns = false,
                AllowUserToAddRows = false,
                RowHeadersVisible = false,
                ReadOnly = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
            };
            dgvClients.Columns.AddRange(new DataGridViewColumn[]
            {
                new DataGridViewTextBoxColumn { Name = "IP", HeaderText = "客户端IP", FillWeight = 15 },
                new DataGridViewTextBoxColumn { Name = "Port", HeaderText = "端口", FillWeight = 8 },
                new DataGridViewTextBoxColumn { Name = "ConnectTime", HeaderText = "连接时间", FillWeight = 20 },
                new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "状态", FillWeight = 8 },
                new DataGridViewTextBoxColumn { Name = "RequestCount", HeaderText = "请求次数", FillWeight = 8 },
                new DataGridViewTextBoxColumn { Name = "ResponseCount", HeaderText = "响应次数", FillWeight = 8 },
                new DataGridViewTextBoxColumn { Name = "LastFuncCode", HeaderText = "最后功能码", FillWeight = 12 },
                new DataGridViewTextBoxColumn { Name = "LastFuncDesc", HeaderText = "功能说明", FillWeight = 15 },
                new DataGridViewTextBoxColumn { Name = "LastRequestDataCount", HeaderText = "请求数据个数", FillWeight = 10 }
            });
            pnlClient.Controls.Add(dgvClients);

            // ========== 日志面板 ==========
            pnlLog = new GroupBox { Text = "实时数据流", Font = new Font("微软雅黑", 9F) };
            this.Controls.Add(pnlLog);

            btnClearLog = new Button { Text = "清空日志", Font = new Font("微软雅黑", 9F), Width = 80 };
            btnClearLog.Click += BtnClearLog_Click;
            pnlLog.Controls.Add(btnClearLog);

            rtbDataStream = new RichTextBox
            {
                ReadOnly = true,
                Font = new Font("Consolas", 9F),
                MaxLength = 100000,
                ScrollBars = RichTextBoxScrollBars.Vertical
            };
            pnlLog.Controls.Add(rtbDataStream);

            // ========== 定时器 ==========
            randomUpdateTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            randomUpdateTimer.Tick += RandomUpdateTimer_Tick;
        }

        private void BtnClearLog_Click(object sender, EventArgs e)
        {
            rtbDataStream.Clear();
        }

        private void BtnNextPage_Click(object sender, EventArgs e)
        {
            if (currentPage < 2)
            {
                currentPage++;
                UpdatePageButtons();
                RefreshCurrentPageData();
            }
        }

        private void BtnPrevPage_Click(object sender, EventArgs e)
        {
            if (currentPage > 1)
            {
                currentPage--;
                UpdatePageButtons();
                RefreshCurrentPageData();
            }
        }

        private void CboDataType_SelectedIndexChanged(object sender, EventArgs e)
        {
            currentPage = 1;
            UpdatePageButtons();
            RefreshCurrentPageData();
        }

        private void BtnStop_Click(object sender, EventArgs e)
        {
            StopServer();
        }

        private void OnFormShown(object sender, EventArgs e)
        {
            RefreshCurrentPageData();
            RefreshClientList();
            UpdateLocalIPLabel();
            Form_Resize(sender, e);
            // 初始化翻页按钮状态
            UpdatePageButtons();
        }

        private void UpdateLocalIPLabel()
        {
            try
            {
                var ipAddresses = Dns.GetHostEntry(Dns.GetHostName())
                    .AddressList
                    .Where(ip => ip.AddressFamily == AddressFamily.InterNetwork)
                    .Select(ip => ip.ToString())
                    .ToList();

                string ipText = "本机IPv4地址：" + (ipAddresses.Count > 0 ? string.Join(" | ", ipAddresses) : "未检测到");
                lblLocalIPs.Text = ipText;
            }
            catch (Exception ex)
            {
                lblLocalIPs.Text = $"本机IPv4地址：获取失败 - {ex.Message}";
            }
        }
        #endregion

        #region 界面布局
        // 修复警告：使用override关键字重写基类的InitLayout方法
        protected override void InitLayout()
        {
            // 调用基类的InitLayout方法，保证Form的基础布局逻辑
            base.InitLayout();

            // 配置面板控件布局 - 优化：调整控件Y坐标，确保垂直居中
            SetControlLocation(pnlConfig.Controls["lblPort"], new Point(10, 15)); // Y=15，垂直居中
            SetControlLocation(txtPort, new Point(85, 15)); // 标签宽度70+间距15=85
            SetControlLocation(pnlConfig.Controls["lblSlaveAddr"], new Point(185, 15)); // 端口框90+间距10=185
            SetControlLocation(txtSlaveAddr, new Point(260, 15)); // 标签宽度70+间距5=260
            SetControlLocation(btnStart, new Point(360, 15)); // 地址框90+间距10=360
            SetControlLocation(btnStop, new Point(470, 15)); // 启动按钮100+间距10=470
            SetControlLocation(pnlConfig.Controls["lblDataType"], new Point(580, 15)); // 停止按钮100+间距10=580
            SetControlLocation(pnlConfig.Controls["cboDataType"], new Point(660, 15)); // 标签宽度70+间距10=660
            SetControlLocation(pnlConfig.Controls["lblLocalIPs"], new Point(10, 50)); // 第二行显示IP，Y=50

            // 翻页面板控件布局 - 修复：调整标签宽度，确保下一页按钮可见
            SetControlLocation(pnlPage.Controls["btnPrevPage"], new Point(10, 5));
            SetControlLocation(lblPageInfo, new Point(100, 5));
            lblPageInfo.Width = 120; // 缩小标签宽度，避免遮挡下一页按钮
            SetControlLocation(pnlPage.Controls["btnNextPage"], new Point(230, 5)); // 调整下一页按钮位置

            // 日志面板控件布局
            SetControlLocation(btnClearLog, new Point(10, 15));
        }

        // 辅助方法：安全设置控件位置
        private void SetControlLocation(Control ctrl, Point location)
        {
            if (ctrl != null)
            {
                ctrl.Location = location;
            }
        }

        // 窗口大小变化时自适应布局 - 优化：确保配置面板高度足够
        private void Form_Resize(object sender, EventArgs e)
        {
            if (this.WindowState == FormWindowState.Minimized) return;

            int clientWidth = this.ClientSize.Width - 20;
            int clientHeight = this.ClientSize.Height - 20;

            // 配置面板：占宽度100%，高度110px（原100px），确保IP标签和输入框不重叠
            if (pnlConfig != null)
            {
                pnlConfig.Size = new Size(clientWidth, 110); // 增加10px高度
                pnlConfig.Location = new Point(10, 10);
                // 确保IP标签宽度足够显示完整内容
                if (lblLocalIPs != null)
                    lblLocalIPs.Size = new Size(clientWidth - 20, 35); // 增加IP标签高度
            }

            // 数据面板：配置面板下方，占宽度100%，高度40%
            int dataPanelHeight = (int)(clientHeight * 0.4);
            if (pnlData != null)
            {
                pnlData.Size = new Size(clientWidth, dataPanelHeight);
                pnlData.Location = new Point(10, pnlConfig.Bottom + 10);
            }

            // 5组数据表格自适应宽度
            int groupWidth = (clientWidth - 60) / 5;
            int groupHeight = dataPanelHeight - 20;
            SetControlSize(dgvGroup1, new Size(groupWidth, groupHeight));
            SetControlSize(dgvGroup2, new Size(groupWidth, groupHeight));
            SetControlSize(dgvGroup3, new Size(groupWidth, groupHeight));
            SetControlSize(dgvGroup4, new Size(groupWidth, groupHeight));
            SetControlSize(dgvGroup5, new Size(groupWidth, groupHeight));

            SetControlLocation(dgvGroup1, new Point(10, 10));
            SetControlLocation(dgvGroup2, new Point(10 + groupWidth + 10, 10));
            SetControlLocation(dgvGroup3, new Point(10 + (groupWidth + 10) * 2, 10));
            SetControlLocation(dgvGroup4, new Point(10 + (groupWidth + 10) * 3, 10));
            SetControlLocation(dgvGroup5, new Point(10 + (groupWidth + 10) * 4, 10));

            // 翻页面板：数据面板下方，占宽度100%，高度40px - 修复：确保翻页控件完整显示
            if (pnlPage != null)
            {
                pnlPage.Size = new Size(clientWidth, 40);
                pnlPage.Location = new Point(10, pnlData.Bottom + 10);

                // 重新调整翻页控件位置，确保都可见
                btnPrevPage.Location = new Point((pnlPage.Width - 280) / 2, 5); // 居中显示
                lblPageInfo.Location = new Point(btnPrevPage.Right + 10, 5);
                btnNextPage.Location = new Point(lblPageInfo.Right + 10, 5);
            }

            // 客户端面板：翻页面板下方，占宽度100%，高度15%
            int clientPanelHeight = (int)(clientHeight * 0.15);
            if (pnlClient != null)
            {
                pnlClient.Size = new Size(clientWidth, clientPanelHeight);
                pnlClient.Location = new Point(10, pnlPage.Bottom + 10);
            }
            if (dgvClients != null)
            {
                dgvClients.Size = new Size(pnlClient.Width - 20, pnlClient.Height - 30);
                dgvClients.Location = new Point(10, 20);
            }

            // 日志面板：客户端面板下方，占剩余高度
            int logPanelTop = pnlClient.Bottom + 10;
            int logPanelHeight = clientHeight - logPanelTop - 10;
            if (pnlLog != null)
            {
                pnlLog.Size = new Size(clientWidth, logPanelHeight);
                pnlLog.Location = new Point(10, logPanelTop);
            }
            if (rtbDataStream != null)
            {
                rtbDataStream.Size = new Size(pnlLog.Width - 20, pnlLog.Height - 50);
                rtbDataStream.Location = new Point(10, 45);
            }

            // 刷新IP列表
            UpdateLocalIPLabel();
            RefreshCurrentPageData();

            // 强制刷新客户端列表列宽
            if (dgvClients != null)
                dgvClients.AutoResizeColumns();
        }

        // 辅助方法：安全设置控件大小
        private void SetControlSize(Control ctrl, Size size)
        {
            if (ctrl != null)
            {
                ctrl.Size = size;
            }
        }

        private DataGridView CreateDataGridView()
        {
            DataGridView dgv = new DataGridView
            {
                AutoGenerateColumns = false,
                ReadOnly = true,
                AllowUserToAddRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false
            };

            dgv.Columns.AddRange(new DataGridViewColumn[]
            {
                new DataGridViewTextBoxColumn
                {
                    Name = "Address",
                    HeaderText = "地址",
                    DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter }
                },
                new DataGridViewTextBoxColumn
                {
                    Name = "Value",
                    HeaderText = "值",
                    DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter }
                }
            });

            // 双击修改数据
            dgv.CellDoubleClick += Dgv_CellDoubleClick;

            return dgv;
        }

        private void Dgv_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            DataGridView dgvSender = (DataGridView)sender;
            int groupTag = GetDataGridViewGroupIndex(dgvSender);
            // 计算当前双击行对应的真实数据索引
            _doubleClickDataIndex = (currentPage - 1) * pageSize + (groupTag * groupRowCount) + e.RowIndex;
            if (_doubleClickDataIndex >= 200) return;

            string addr = $"{cboDataType.SelectedIndex + 1}x-{_doubleClickDataIndex}";
            string value = GetDataValue(_doubleClickDataIndex);
            bool isRandom = GetRandomStatus(_doubleClickDataIndex);

            DataEditForm form = new DataEditForm(addr, value, cboDataType.SelectedIndex, _doubleClickDataIndex, isRandom);
            form.OnDataSaved += DataEditForm_OnDataSaved;
            form.Show(this);
        }

        // 核心修正：使用双击时存储的索引，而非左侧选中行索引
        private void DataEditForm_OnDataSaved(string newValue, bool isRandomUpdate)
        {
            try
            {
                // 直接使用双击时记录的索引，不再获取左侧选中行
                if (_doubleClickDataIndex < 0 || _doubleClickDataIndex >= 200)
                {
                    MessageBox.Show("无效的数据索引", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                // 修改双击行对应的数据
                UpdateDataValue(_doubleClickDataIndex, newValue);
                UpdateRandomStatus(_doubleClickDataIndex, isRandomUpdate);
                Log($"修改数据 | {cboDataType.SelectedIndex + 1}x-{_doubleClickDataIndex} | 新值：{newValue} | 随机更新：{(isRandomUpdate ? "开启" : "关闭")}", "INFO");
                RefreshCurrentPageData();

                // 重置双击索引
                _doubleClickDataIndex = -1;
            }
            catch (Exception ex)
            {
                Log($"修改失败 | {ex.Message}", "ERROR");
                MessageBox.Show($"修改失败：{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _doubleClickDataIndex = -1;
            }
        }

        // 辅助方法：获取DataGridView所属组索引
        private int GetDataGridViewGroupIndex(DataGridView dgv)
        {
            if (dgv == dgvGroup1) return 0;
            if (dgv == dgvGroup2) return 1;
            if (dgv == dgvGroup3) return 2;
            if (dgv == dgvGroup4) return 3;
            if (dgv == dgvGroup5) return 4;
            return -1;
        }

        // 移除：不再使用左侧选中行索引的方法
        // private int GetSelectedDataGridViewGroupIndex()
        // {
        //     if (dgvGroup1.SelectedRows.Count > 0) return 0;
        //     if (dgvGroup2.SelectedRows.Count > 0) return 1;
        //     if (dgvGroup3.SelectedRows.Count > 0) return 2;
        //     if (dgvGroup4.SelectedRows.Count > 0) return 3;
        //     if (dgvGroup5.SelectedRows.Count > 0) return 4;
        //     return 0;
        // }
        #endregion

        #region 数据操作
        private void RefreshCurrentPageData()
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;

            if (this.InvokeRequired)
            {
                this.Invoke(new Action(RefreshCurrentPageData));
                return;
            }

            int start = (currentPage - 1) * pageSize;

            Dictionary<DataGridView, int> selectedRows = new Dictionary<DataGridView, int>();
            selectedRows.Add(dgvGroup1, GetSelectedRowIndex(dgvGroup1));
            selectedRows.Add(dgvGroup2, GetSelectedRowIndex(dgvGroup2));
            selectedRows.Add(dgvGroup3, GetSelectedRowIndex(dgvGroup3));
            selectedRows.Add(dgvGroup4, GetSelectedRowIndex(dgvGroup4));
            selectedRows.Add(dgvGroup5, GetSelectedRowIndex(dgvGroup5));

            RefreshGroupData(dgvGroup1, start + 0 * groupRowCount);
            RefreshGroupData(dgvGroup2, start + 1 * groupRowCount);
            RefreshGroupData(dgvGroup3, start + 2 * groupRowCount);
            RefreshGroupData(dgvGroup4, start + 3 * groupRowCount);
            RefreshGroupData(dgvGroup5, start + 4 * groupRowCount);

            RestoreSelectedRows(selectedRows);
        }

        // 辅助方法：获取选中行索引
        private int GetSelectedRowIndex(DataGridView dgv)
        {
            if (dgv != null && dgv.SelectedRows.Count > 0)
            {
                return dgv.SelectedRows[0].Index;
            }
            return -1;
        }

        // 辅助方法：恢复选中行
        private void RestoreSelectedRows(Dictionary<DataGridView, int> selectedRows)
        {
            foreach (var kvp in selectedRows)
            {
                if (kvp.Key != null && kvp.Value >= 0 && kvp.Value < kvp.Key.Rows.Count)
                {
                    kvp.Key.ClearSelection();
                    kvp.Key.Rows[kvp.Value].Selected = true;
                }
            }
        }

        private void RefreshGroupData(DataGridView dgv, int startIndex)
        {
            if (dgv == null || dgv.IsDisposed) return;

            dgv.Rows.Clear();
            int end = Math.Min(startIndex + groupRowCount, 200);

            if (dgv.Columns.Contains("Address"))
                dgv.Columns["Address"].Width = (dgv.Width / 2) - 5;
            if (dgv.Columns.Contains("Value"))
                dgv.Columns["Value"].Width = (dgv.Width / 2) - 5;

            for (int i = startIndex; i < end; i++)
            {
                string addr = $"{cboDataType.SelectedIndex + 1}x-{i}";
                string value = GetDataValue(i);
                bool isRandom = GetRandomStatus(i);

                int rowIdx = dgv.Rows.Add(addr, value);
                dgv.Rows[rowIdx].DefaultCellStyle.BackColor = isRandom ? randomUpdateBackColor : normalBackColor;
            }
        }

        private string GetDataValue(int index)
        {
            switch (cboDataType.SelectedIndex)
            {
                case 0: return coilData1x[index].ToString();
                case 1: return discreteData2x[index].ToString();
                case 2: return inputReg3x[index].ToString();
                case 3: return holdReg4x[index].ToString();
                default: return "";
            }
        }

        private void UpdateDataValue(int index, string value)
        {
            switch (cboDataType.SelectedIndex)
            {
                case 0: coilData1x[index] = value.Equals("True", StringComparison.OrdinalIgnoreCase) || value == "1"; break;
                case 1: discreteData2x[index] = value.Equals("True", StringComparison.OrdinalIgnoreCase) || value == "1"; break;
                case 2: inputReg3x[index] = ushort.Parse(value); break;
                case 3: holdReg4x[index] = ushort.Parse(value); break;
            }
        }

        private bool GetRandomStatus(int index)
        {
            switch (cboDataType.SelectedIndex)
            {
                case 0: return coilRandomEnable[index];
                case 1: return discreteRandomEnable[index];
                case 2: return inputRandomEnable[index];
                case 3: return holdRandomEnable[index];
                default: return false;
            }
        }

        private void UpdateRandomStatus(int index, bool isEnabled)
        {
            switch (cboDataType.SelectedIndex)
            {
                case 0: coilRandomEnable[index] = isEnabled; break;
                case 1: discreteRandomEnable[index] = isEnabled; break;
                case 2: inputRandomEnable[index] = isEnabled; break;
                case 3: holdRandomEnable[index] = isEnabled; break;
            }
        }

        private void UpdatePageButtons()
        {
            if (btnPrevPage != null)
                btnPrevPage.Enabled = currentPage > 1;
            if (btnNextPage != null)
                btnNextPage.Enabled = currentPage < totalPages;
            if (lblPageInfo != null)
                lblPageInfo.Text = $"第 {currentPage} 页 / 共 {totalPages} 页";
        }
        #endregion

        #region 服务端控制
        private void BtnStart_Click(object sender, EventArgs e)
        {
            int parsedPort;
            if (!int.TryParse(txtPort.Text.Trim(), out parsedPort) || parsedPort < 1 || parsedPort > 65535)
            {
                MessageBox.Show("请输入有效端口（1-65535）", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                txtPort.Focus();
                return;
            }

            byte parsedSlaveAddr;
            if (!byte.TryParse(txtSlaveAddr.Text.Trim(), out parsedSlaveAddr) || parsedSlaveAddr < 1 || parsedSlaveAddr > 247)
            {
                MessageBox.Show("请输入有效从站地址（1-247）", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                txtSlaveAddr.Focus();
                return;
            }

            port = parsedPort;
            slaveAddress = parsedSlaveAddr;

            try
            {
                tcpListener = new TcpListener(IPAddress.Any, port);
                tcpListener.Start();
                isServerRunning = true;

                txtPort.Enabled = false;
                txtSlaveAddr.Enabled = false;
                btnStart.Enabled = false;
                btnStop.Enabled = true;

                listenThread = new Thread(ListenClients) { IsBackground = true };
                listenThread.Start();

                randomUpdateTimer.Start();

                Log($"服务启动成功 | 端口：{port} | 从站地址：{slaveAddress}", "INFO");
                MessageBox.Show("服务启动成功！", "成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Log($"启动失败：{ex.Message}", "ERROR");
                MessageBox.Show($"启动失败：{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void StopServer()
        {
            try
            {
                isServerRunning = false;

                randomUpdateTimer.Stop();

                if (tcpListener != null)
                {
                    try { tcpListener.Stop(); }
                    catch (Exception ex) { Log($"停止监听失败：{ex.Message}", "WARN"); }
                }

                lock (clientLock)
                {
                    List<ClientInfo> clientsCopy = new List<ClientInfo>(connectedClients);
                    foreach (var client in clientsCopy)
                    {
                        try { if (client.TcpClient != null) client.TcpClient.Close(); }
                        catch (Exception ex) { Log($"关闭客户端连接失败：{ex.Message}", "WARN"); }
                    }
                    connectedClients.Clear();
                }

                txtPort.Enabled = true;
                txtSlaveAddr.Enabled = true;
                btnStart.Enabled = true;
                btnStop.Enabled = false;

                Log("服务已停止", "INFO");
                RefreshClientList();
                MessageBox.Show("服务已停止", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Log($"停止失败：{ex.Message}", "ERROR");
                MessageBox.Show($"停止失败：{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ListenClients()
        {
            while (isServerRunning)
            {
                try
                {
                    TcpClient client = tcpListener.AcceptTcpClient();
                    IPEndPoint ep = (IPEndPoint)client.Client.RemoteEndPoint;

                    lock (clientLock)
                    {
                        connectedClients.Add(new ClientInfo
                        {
                            ClientIP = ep.Address.ToString(),
                            ClientPort = ep.Port,
                            ConnectTime = DateTime.Now,
                            Status = "在线",
                            RequestCount = 0,
                            ResponseCount = 0,
                            LastFuncCode = "-",
                            LastFuncDesc = "-",
                            LastRequestDataCount = 0,
                            TcpClient = client
                        });
                    }

                    Log($"客户端连接 | {ep.Address}:{ep.Port}", "CONNECT");
                    RefreshClientList();

                    Thread clientThread = new Thread(() => HandleClient(client, ep.Address.ToString(), ep.Port));
                    clientThread.IsBackground = true;
                    clientThread.Start();
                }
                catch (SocketException) { break; }
                catch (Exception ex) { Log($"监听异常：{ex.Message}", "ERROR"); }
            }
        }

        private void RandomUpdateTimer_Tick(object sender, EventArgs e)
        {
            if (!isServerRunning) return;

            try
            {
                for (int i = 0; i < 200; i++)
                {
                    bool update = random.Next(100) < 10;
                    if (update)
                    {
                        if (coilRandomEnable[i]) coilData1x[i] = !coilData1x[i];
                        if (discreteRandomEnable[i]) discreteData2x[i] = !discreteData2x[i];
                        if (inputRandomEnable[i]) inputReg3x[i] = (ushort)random.Next(65536);
                        if (holdRandomEnable[i]) holdReg4x[i] = (ushort)random.Next(65536);
                    }
                }

                BeginInvoke(new Action(RefreshCurrentPageData));
            }
            catch (Exception ex)
            {
                Log($"随机更新异常：{ex.Message}", "ERROR");
            }
        }
        #endregion

        #region Modbus核心处理
        private void HandleClient(TcpClient client, string ip, int port)
        {
            NetworkStream stream = null;
            try
            {
                stream = client.GetStream();
                byte[] buffer = new byte[2048];
                int bytesRead;

                while (isServerRunning && client.Connected)
                {
                    bytesRead = stream.Read(buffer, 0, buffer.Length);
                    if (bytesRead == 0) break;

                    byte[] req = new byte[bytesRead];
                    Array.Copy(buffer, req, bytesRead);

                    Log($"接收数据 | {ip}:{port} | {BytesToHex(req)}", "RECV");

                    ClientInfo clientInfo = null;
                    lock (clientLock)
                    {
                        clientInfo = connectedClients.FirstOrDefault(c => c.ClientIP == ip && c.ClientPort == port);
                        if (clientInfo != null)
                        {
                            clientInfo.RequestCount++;
                            if (req.Length >= 8)
                            {
                                byte funcCode = req[7];
                                clientInfo.LastFuncCode = $"0x{funcCode:X2}";
                                clientInfo.LastFuncDesc = funcCodeDesc.ContainsKey(funcCode) ? funcCodeDesc[funcCode] : "未知功能码";

                                int dataCount = 0;
                                if (req.Length >= 12)
                                {
                                    switch (funcCode)
                                    {
                                        case 0x01:
                                        case 0x02:
                                        case 0x03:
                                        case 0x04:
                                            dataCount = ReadUInt16(req, 10);
                                            break;
                                        case 0x05:
                                        case 0x06:
                                            dataCount = 1;
                                            break;
                                        case 0x0F:
                                        case 0x10:
                                            dataCount = ReadUInt16(req, 10);
                                            break;
                                    }
                                }
                                clientInfo.LastRequestDataCount = dataCount;
                            }
                        }
                    }
                    RefreshClientList();

                    byte[] resp = ProcessRequest(req);
                    if (resp != null)
                    {
                        stream.Write(resp, 0, resp.Length);
                        Log($"发送响应 | {ip}:{port} | {BytesToHex(resp)}", "SEND");

                        lock (clientLock)
                        {
                            if (clientInfo != null) clientInfo.ResponseCount++;
                        }
                        RefreshClientList();
                    }
                }
            }
            catch (Exception ex) { Log($"客户端处理异常 | {ip}:{port} | {ex.Message}", "ERROR"); }
            finally
            {
                try { if (stream != null) stream.Close(); } catch { }
                try { client.Close(); } catch { }

                lock (clientLock)
                {
                    var info = connectedClients.FirstOrDefault(c => c.ClientIP == ip && c.ClientPort == port);
                    if (info != null) info.Status = "离线";
                }
                Log($"客户端断开 | {ip}:{port}", "DISCONNECT");
                RefreshClientList();
            }
        }

        private byte[] ProcessRequest(byte[] req)
        {
            if (req.Length < 8) return null;

            ushort transId = ReadUInt16(req, 0);
            ushort protoId = ReadUInt16(req, 2);
            ushort len = ReadUInt16(req, 4);
            byte slaveAddr = req[6];
            byte funcCode = req[7];

            if (protoId != 0) return CreateErrorResp(transId, slaveAddr, funcCode, 0x01);
            if (slaveAddr != this.slaveAddress) return CreateErrorResp(transId, slaveAddr, funcCode, 0x02);
            if (len != req.Length - 6) return CreateErrorResp(transId, slaveAddr, funcCode, 0x03);

            switch (funcCode)
            {
                case 0x01: return ReadCoils(req, transId, slaveAddr);
                case 0x02: return ReadDiscreteInputs(req, transId, slaveAddr);
                case 0x03: return ReadHoldingRegs(req, transId, slaveAddr);
                case 0x04: return ReadInputRegs(req, transId, slaveAddr);
                case 0x05: return WriteSingleCoil(req, transId, slaveAddr);
                case 0x06: return WriteSingleReg(req, transId, slaveAddr);
                case 0x0F: return WriteMultipleCoils(req, transId, slaveAddr);
                case 0x10: return WriteMultipleRegs(req, transId, slaveAddr);
                default: return CreateErrorResp(transId, slaveAddr, funcCode, 0x01);
            }
        }

        private byte[] ReadCoils(byte[] req, ushort transId, byte slaveAddr)
        {
            ushort start = ReadUInt16(req, 8);
            ushort count = ReadUInt16(req, 10);

            if (start + count > 200 || count == 0) return CreateErrorResp(transId, slaveAddr, 0x01, 0x02);

            int byteCount = (count + 7) / 8;
            byte[] data = new byte[byteCount];

            for (int i = 0; i < count; i++)
            {
                if (coilData1x[start + i])
                {
                    int byteIdx = i / 8;
                    int bitIdx = i % 8;
                    data[byteIdx] |= (byte)(1 << bitIdx);
                }
            }

            return BuildResp(transId, slaveAddr, new byte[] { 0x01, (byte)byteCount }.Concat(data).ToArray());
        }

        private byte[] ReadDiscreteInputs(byte[] req, ushort transId, byte slaveAddr)
        {
            ushort start = ReadUInt16(req, 8);
            ushort count = ReadUInt16(req, 10);

            if (start + count > 200 || count == 0) return CreateErrorResp(transId, slaveAddr, 0x02, 0x02);

            int byteCount = (count + 7) / 8;
            byte[] data = new byte[byteCount];

            for (int i = 0; i < count; i++)
            {
                if (discreteData2x[start + i])
                {
                    int byteIdx = i / 8;
                    int bitIdx = i % 8;
                    data[byteIdx] |= (byte)(1 << bitIdx);
                }
            }

            return BuildResp(transId, slaveAddr, new byte[] { 0x02, (byte)byteCount }.Concat(data).ToArray());
        }

        private byte[] ReadHoldingRegs(byte[] req, ushort transId, byte slaveAddr)
        {
            ushort start = ReadUInt16(req, 8);
            ushort count = ReadUInt16(req, 10);

            if (start + count > 200 || count == 0) return CreateErrorResp(transId, slaveAddr, 0x03, 0x02);

            int byteCount = count * 2;
            byte[] data = new byte[byteCount];

            for (int i = 0; i < count; i++)
            {
                ushort val = holdReg4x[start + i];
                data[i * 2] = (byte)(val >> 8);
                data[i * 2 + 1] = (byte)(val & 0xFF);
            }

            return BuildResp(transId, slaveAddr, new byte[] { 0x03, (byte)byteCount }.Concat(data).ToArray());
        }

        private byte[] ReadInputRegs(byte[] req, ushort transId, byte slaveAddr)
        {
            ushort start = ReadUInt16(req, 8);
            ushort count = ReadUInt16(req, 10);

            if (start + count > 200 || count == 0) return CreateErrorResp(transId, slaveAddr, 0x04, 0x02);

            int byteCount = count * 2;
            byte[] data = new byte[byteCount];

            for (int i = 0; i < count; i++)
            {
                ushort val = inputReg3x[start + i];
                data[i * 2] = (byte)(val >> 8);
                data[i * 2 + 1] = (byte)(val & 0xFF);
            }

            return BuildResp(transId, slaveAddr, new byte[] { 0x04, (byte)byteCount }.Concat(data).ToArray());
        }

        private byte[] WriteSingleCoil(byte[] req, ushort transId, byte slaveAddr)
        {
            ushort addr = ReadUInt16(req, 8);
            ushort val = ReadUInt16(req, 10);

            if (addr >= 200) return CreateErrorResp(transId, slaveAddr, 0x05, 0x02);

            coilData1x[addr] = val == 0xFF00;
            RefreshCurrentPageData();

            return BuildResp(transId, slaveAddr, new byte[] { 0x05, (byte)(addr >> 8), (byte)addr, (byte)(val >> 8), (byte)val });
        }

        private byte[] WriteSingleReg(byte[] req, ushort transId, byte slaveAddr)
        {
            ushort addr = ReadUInt16(req, 8);
            ushort val = ReadUInt16(req, 10);

            if (addr >= 200) return CreateErrorResp(transId, slaveAddr, 0x06, 0x02);

            holdReg4x[addr] = val;
            RefreshCurrentPageData();

            return BuildResp(transId, slaveAddr, new byte[] { 0x06, (byte)(addr >> 8), (byte)addr, (byte)(val >> 8), (byte)val });
        }

        private byte[] WriteMultipleCoils(byte[] req, ushort transId, byte slaveAddr)
        {
            ushort start = ReadUInt16(req, 8);
            ushort count = ReadUInt16(req, 10);
            byte byteCount = req[12];

            if (start + count > 200 || count == 0 || byteCount != (count + 7) / 8)
                return CreateErrorResp(transId, slaveAddr, 0x0F, 0x02);

            for (int i = 0; i < count; i++)
            {
                int byteIdx = i / 8;
                int bitIdx = i % 8;
                coilData1x[start + i] = (req[13 + byteIdx] & (1 << bitIdx)) != 0;
            }

            RefreshCurrentPageData();
            return BuildResp(transId, slaveAddr, new byte[] { 0x0F, (byte)(start >> 8), (byte)start, (byte)(count >> 8), (byte)count });
        }

        private byte[] WriteMultipleRegs(byte[] req, ushort transId, byte slaveAddr)
        {
            ushort start = ReadUInt16(req, 8);
            ushort count = ReadUInt16(req, 10);
            byte byteCount = req[12];

            if (start + count > 200 || count == 0 || byteCount != count * 2)
                return CreateErrorResp(transId, slaveAddr, 0x10, 0x02);

            for (int i = 0; i < count; i++)
            {
                ushort val = (ushort)((req[13 + i * 2] << 8) | req[14 + i * 2]);
                holdReg4x[start + i] = val;
            }

            RefreshCurrentPageData();
            return BuildResp(transId, slaveAddr, new byte[] { 0x10, (byte)(start >> 8), (byte)start, (byte)(count >> 8), (byte)count });
        }

        private byte[] BuildResp(ushort transId, byte slaveAddr, byte[] pdu)
        {
            byte[] resp = new byte[7 + pdu.Length];
            WriteUInt16(transId, resp, 0);
            WriteUInt16(0, resp, 2);
            WriteUInt16((ushort)(pdu.Length + 1), resp, 4);
            resp[6] = slaveAddr;
            Array.Copy(pdu, 0, resp, 7, pdu.Length);
            return resp;
        }

        private byte[] CreateErrorResp(ushort transId, byte slaveAddr, byte funcCode, byte exCode)
        {
            return BuildResp(transId, slaveAddr, new byte[] { (byte)(funcCode | 0x80), exCode });
        }

        private ushort ReadUInt16(byte[] buf, int offset)
        {
            return (ushort)((buf[offset] << 8) | buf[offset + 1]);
        }

        private void WriteUInt16(ushort val, byte[] buf, int offset)
        {
            buf[offset] = (byte)(val >> 8);
            buf[offset + 1] = (byte)val;
        }

        private string BytesToHex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder();
            foreach (byte b in bytes) sb.Append($"{b:X2} ");
            return sb.ToString().Trim();
        }
        #endregion

        #region 辅助功能
        private void Log(string msg, string level)
        {
            if (!this.IsHandleCreated || rtbDataStream == null) return;

            this.BeginInvoke(new Action(() =>
            {
                Color color = GetLogColor(level);
                string log = $"[{DateTime.Now:HH:mm:ss.fff}] [{level}] {msg}";

                rtbDataStream.SelectionStart = rtbDataStream.TextLength;
                rtbDataStream.SelectionColor = color;
                rtbDataStream.AppendText(log + Environment.NewLine);
                rtbDataStream.ScrollToCaret();
            }));
        }

        private Color GetLogColor(string level)
        {
            switch (level)
            {
                case "CONNECT": return Color.Green;
                case "DISCONNECT": return Color.Orange;
                case "RECV": return Color.Blue;
                case "SEND": return Color.DarkBlue;
                case "WARN": return Color.OrangeRed;
                case "ERROR": return Color.Red;
                default: return Color.Black;
            }
        }

        private void RefreshClientList()
        {
            if (!this.IsHandleCreated || dgvClients == null) return;

            this.BeginInvoke(new Action(() =>
            {
                dgvClients.Rows.Clear();
                lock (clientLock)
                {
                    foreach (var client in connectedClients)
                    {
                        dgvClients.Rows.Add(
                            client.ClientIP,
                            client.ClientPort,
                            client.ConnectTime.ToString("HH:mm:ss.fff"),
                            client.Status,
                            client.RequestCount,
                            client.ResponseCount,
                            client.LastFuncCode,
                            client.LastFuncDesc,
                            client.LastRequestDataCount
                        );
                    }
                }
                dgvClients.AutoResizeColumns();
            }));
        }
        #endregion
    }

    #region 数据修改弹窗
    public class DataEditForm : Form
    {
        private TextBox txtValue;
        private CheckBox chkRandom;
        private int dataIndex, dataType;

        public event Action<string, bool> OnDataSaved;

        public DataEditForm(string addr, string val, int type, int index, bool isRandom)
        {
            dataIndex = index;
            dataType = type;
            InitializeUI(addr, val, isRandom);
        }

        private void InitializeUI(string addr, string val, bool isRandom)
        {
            this.Text = $"修改数据 - {addr}";
            this.Size = new Size(350, 230);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;

            Label lblAddr = new Label { Text = $"地址：{addr}", Location = new Point(20, 20), Size = new Size(300, 25), Font = new Font("微软雅黑", 10F, FontStyle.Bold) };
            this.Controls.Add(lblAddr);

            Label lblValue = new Label { Text = "新值：", Location = new Point(20, 60), Size = new Size(60, 25), Font = new Font("微软雅黑", 9F) };
            this.Controls.Add(lblValue);

            txtValue = new TextBox { Text = val, Location = new Point(80, 60), Size = new Size(240, 25), Font = new Font("微软雅黑", 9F) };
            this.Controls.Add(txtValue);

            chkRandom = new CheckBox { Text = "启用随机更新", Location = new Point(20, 95), Size = new Size(120, 25), Checked = isRandom, Font = new Font("微软雅黑", 9F) };
            this.Controls.Add(chkRandom);

            string hint = GetHint();
            Label lblHint = new Label { Text = hint, Location = new Point(20, 130), Size = new Size(300, 20), ForeColor = Color.Gray, Font = new Font("微软雅黑", 8F) };
            this.Controls.Add(lblHint);

            Button btnSave = new Button { Text = "保存", Location = new Point(120, 160), Size = new Size(80, 30), Font = new Font("微软雅黑", 9F) };
            btnSave.Click += BtnSave_Click;
            this.Controls.Add(btnSave);

            Button btnCancel = new Button { Text = "取消", Location = new Point(210, 160), Size = new Size(80, 30), Font = new Font("微软雅黑", 9F) };
            btnCancel.Click += BtnCancel_Click;
            this.Controls.Add(btnCancel);

            this.Shown += DataEditForm_Shown;
        }

        private void DataEditForm_Shown(object sender, EventArgs e)
        {
            txtValue.Focus();
            txtValue.SelectAll();
        }

        private void BtnCancel_Click(object sender, EventArgs e)
        {
            this.Close();
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            string val = txtValue.Text.Trim();
            if (string.IsNullOrEmpty(val))
            {
                MessageBox.Show("值不能为空", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                ValidateValue(val);
                OnDataSaved?.Invoke(val, chkRandom.Checked);
                this.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                txtValue.Focus();
                txtValue.SelectAll();
            }
        }

        private void ValidateValue(string val)
        {
            switch (dataType)
            {
                case 0:
                case 1:
                    if (!val.Equals("True", StringComparison.OrdinalIgnoreCase) && !val.Equals("False", StringComparison.OrdinalIgnoreCase) && val != "0" && val != "1")
                        throw new Exception("仅支持 True/False 或 1/0");
                    break;
                case 2:
                case 3:
                    ushort num;
                    if (!ushort.TryParse(val, out num) || num < 0 || num > 65535)
                        throw new Exception("仅支持0-65535之间的整数");
                    break;
            }
        }

        private string GetHint()
        {
            switch (dataType)
            {
                case 0: return "提示：线圈仅支持 True/False 或 1/0";
                case 1: return "提示：离散输入仅支持 True/False 或 1/0";
                case 2: return "提示：输入寄存器仅支持0-65535之间的整数";
                case 3: return "提示：保持寄存器仅支持0-65535之间的整数";
                default: return "";
            }
        }
    }
    #endregion

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ModbusServerForm());
        }
    }
}