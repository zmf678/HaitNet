package com.haitnet

import android.Manifest
import android.app.Activity
import android.content.Intent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.location.LocationManager
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.provider.Settings
import android.net.wifi.WifiNetworkSuggestion
import android.net.wifi.WifiManager
import android.view.View
import android.widget.TextView
import android.widget.ArrayAdapter
import android.widget.AutoCompleteTextView
import android.text.method.PasswordTransformationMethod
import android.widget.Toast
import androidx.activity.OnBackPressedCallback
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import androidx.core.widget.doAfterTextChanged
import com.google.android.material.button.MaterialButton
import com.google.android.material.button.MaterialButtonToggleGroup
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.materialswitch.MaterialSwitch
import com.google.android.material.textfield.TextInputEditText
import com.google.android.material.textfield.TextInputLayout

class MainActivity : AppCompatActivity() {
    private lateinit var prefs: Prefs
    private lateinit var wifi: CampusWifi
    private lateinit var tvStatus: TextView
    private lateinit var tvSub: TextView
    private lateinit var tvLog: TextView
    private lateinit var dot: View
    private lateinit var etUser: AutoCompleteTextView
    private lateinit var etPass: TextInputEditText
    private lateinit var etSsid: AutoCompleteTextView
    private lateinit var toggleOp: MaterialButtonToggleGroup
    private lateinit var swAuto: MaterialSwitch
    private lateinit var btnLogin: MaterialButton
    private lateinit var btnWifi: MaterialButton
    private lateinit var tvIp: TextView
    private lateinit var btnDelete: MaterialButton

    private val handler = Handler(Looper.getMainLooper())
    private var accounts = AccountSettings(emptyList(), -1)
    private var editing = -1
    private var updatingAccount = false
    private var scanning = false
    private var scanReceiver: BroadcastReceiver? = null
    private val finishScan = Runnable { showWifiChoices() }
    private var exitRequested = false
    private var panelPending = false
    private var addPending = false
    private var joinOnly = false
    private var addTarget = ""
    private var probing = false
    private var lastProbedLink: CampusWifi.Link? = null
    private var nextProbe = 0L
    private var onlineLink: CampusWifi.Link? = null
    private var pendingAfterPermission: (() -> Unit)? = null

    private val permissions = registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        wifi.close()
        wifi.start()
        val next = pendingAfterPermission
        pendingAfterPermission = null
        if (hasLocation()) next?.invoke() else toast("请允许精确定位，以识别校园网 Wi-Fi")
        refreshStatus()
    }

    private val addNetworks = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        addPending = false
        val target = addTarget
        addTarget = ""
        if (joinOnly) {
            joinOnly = false
            if (result.resultCode != Activity.RESULT_OK) openWifiSettings()
            return@registerForActivityResult
        }
        if (result.resultCode == Activity.RESULT_OK) {
            startManual(target)
            handler.postDelayed({
                if (NetService.manualPending && wifi.current(prefs.ssidPrefix, target) == null && !isFinishing)
                    openWifiSettings()
            }, 4500)
        } else {
            startManual(target)
            openWifiSettings()
        }
    }

    private val wifiSettings = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        panelPending = false
        refreshStatus()
    }

    private val ticker = object : Runnable {
        override fun run() {
            refreshStatus()
            handler.postDelayed(this, 2000)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (Build.VERSION.SDK_INT >= 27)
            androidx.core.view.WindowCompat.getInsetsController(window, window.decorView).isAppearanceLightNavigationBars = true
        prefs = Prefs(this)
        panelPending = savedInstanceState?.getBoolean("panelPending") == true
        addPending = savedInstanceState?.getBoolean("addPending") == true
        joinOnly = savedInstanceState?.getBoolean("joinOnly") == true
        addTarget = savedInstanceState?.getString("addTarget").orEmpty()
        setContentView(R.layout.activity_main)
        wifi = CampusWifi(this) { handler.post { refreshStatus() } }
        bindViews()
        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() { exitApp() }
        })
        accounts = try { prefs.accounts() } catch (_: Exception) {
            AppLog.error("无法解密已保存的账号")
            AccountSettings(emptyList(), -1)
        }
        etSsid.setText(prefs.ssidPrefix)
        swAuto.isChecked = prefs.autoLogin
        bindChoices()
        showAccount(accounts.selected)

        AppLog.listener = { line ->
            runOnUiThread {
                tvLog.append(line + "\n")
                if (tvLog.lineCount > 400) tvLog.text = tvLog.text.lines().takeLast(200).joinToString("\n")
            }
        }
        tvLog.text = AppLog.snapshot().joinToString("\n", postfix = "\n")
        wifi.start()
        handler.post(ticker)
    }

    override fun onStart() {
        super.onStart()
        if (prefs.serviceEnabled && prefs.autoLogin && hasLocation() && !NetService.manualPending) {
            startGuard(NetService.RESUME)
        }
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putBoolean("panelPending", panelPending)
        outState.putBoolean("addPending", addPending)
        outState.putBoolean("joinOnly", joinOnly)
        outState.putString("addTarget", addTarget)
    }

    override fun onDestroy() {
        finishWifiScan()
        wifi.close()
        handler.removeCallbacksAndMessages(null)
        AppLog.listener = null
        super.onDestroy()
        if (exitRequested) android.os.Process.killProcess(android.os.Process.myPid())
    }

    override fun onStop() {
        super.onStop()
        if (isFinishing && !exitRequested) stopConnection()
    }

    private fun exitApp() {
        exitRequested = true
        stopConnection()
        finishAndRemoveTask()
    }

    private fun stopConnection() {
        prefs.stopGuard()
        stopService(Intent(this, NetService::class.java))
    }

    private fun bindViews() {
        tvStatus = findViewById(R.id.tvStatus)
        tvSub = findViewById(R.id.tvSub)
        tvIp = findViewById(R.id.tvIp)
        tvLog = findViewById(R.id.tvLog)
        dot = findViewById(R.id.dot)
        etUser = findViewById(R.id.etUser)
        etPass = findViewById(R.id.etPass)
        etSsid = findViewById(R.id.etSsid)
        setupDropdown(findViewById(R.id.accountField), etUser)
        setupDropdown(findViewById(R.id.prefixField), etSsid)
        toggleOp = findViewById(R.id.toggleOp)
        swAuto = findViewById(R.id.swAuto)
        btnLogin = findViewById(R.id.btnLogin)
        btnWifi = findViewById(R.id.btnWifi)
        btnDelete = findViewById(R.id.btnDelete)
        btnDelete.setOnClickListener { deleteAccount() }
        btnWifi.setOnClickListener { withWifiPermission { findWifi() } }
        findViewById<MaterialButton>(R.id.btnExit).setOnClickListener { exitApp() }
        etUser.doAfterTextChanged {
            val old = accounts.accounts.getOrNull(editing)
            if (!updatingAccount && old != null && !it.toString().trim().equals(old.username, true)) {
                editing = -1
                hidePassword()
                etPass.text?.clear()
                toggleOp.check(R.id.btnOp0)
                btnDelete.isEnabled = false
            }
        }
        findViewById<MaterialButton>(R.id.btnSave).setOnClickListener {
            if (saveForm()) withWifiPermission {
                prefs.serviceEnabled = true
                startGuard(NetService.REFRESH)
                toast("账号已保存，守护已启动")
            }
        }
        findViewById<MaterialButton>(R.id.btnStop).setOnClickListener {
            stopConnection()
            toast("自动登录已暂停")
        }
        btnLogin.setOnClickListener {
            if (!NetService.manualPending && !addPending && !panelPending && saveForm()) withWifiPermission { connect() }
        }
        findViewById<MaterialButton>(R.id.btnWeb).setOnClickListener {
            withWifiPermission {
                if (wifi.current(prefs.ssidPrefix)?.ipv4.isNullOrEmpty()) toast("请先连接校园网并等待获取 IP")
                else startActivity(Intent(this, WebLoginActivity::class.java))
            }
        }
        findViewById<MaterialButton>(R.id.tvClear).setOnClickListener { tvLog.text = "" }
        findViewById<MaterialButton>(R.id.btnLog).setOnClickListener { button ->
            val panel = findViewById<View>(R.id.logPanel)
            panel.visibility = if (panel.visibility == View.VISIBLE) View.GONE else View.VISIBLE
            (button as MaterialButton).text = if (panel.visibility == View.VISIBLE) "收起" else "展开"
        }
    }

    private fun setupDropdown(layout: TextInputLayout, input: AutoCompleteTextView) {
        layout.endIconMode = TextInputLayout.END_ICON_CUSTOM
        layout.setEndIconDrawable(R.drawable.ic_dropdown)
        input.setDropDownBackgroundResource(R.drawable.bg_dropdown)
        layout.endIconContentDescription = "展开已保存的选项"
        layout.setEndIconOnClickListener {
            if (input.isPopupShowing) input.dismissDropDown()
            else if (input.isEnabled) {
                input.requestFocus()
                input.showDropDown()
            }
        }
    }

    private fun bindChoices() {
        val names = listOf("＋ 新增账号") + accounts.accounts.map { it.label() }
        etUser.setAdapter(ArrayAdapter(this, android.R.layout.simple_dropdown_item_1line, names))
        etUser.setOnItemClickListener { parent, _, position, _ ->
            val label = parent.getItemAtPosition(position).toString()
            val selected = accounts.accounts.indexOfFirst { it.label() == label }
            if (selected < 0) {
                showAccount(-1)
                etUser.requestFocus()
                getSystemService(android.view.inputmethod.InputMethodManager::class.java)
                    .showSoftInput(etUser, android.view.inputmethod.InputMethodManager.SHOW_IMPLICIT)
            }
            else if (persist(accounts.copy(selected = selected))) {
                showAccount(selected)
                if (prefs.serviceEnabled && hasLocation()) startGuard(NetService.REFRESH)
            }
        }
        etSsid.setAdapter(ArrayAdapter(this, android.R.layout.simple_dropdown_item_1line, prefs.prefixes()))
        etSsid.setOnItemClickListener { parent, _, position, _ ->
            val prefix = parent.getItemAtPosition(position).toString()
            try {
                prefs.selectPrefix(prefix)
                if (prefs.serviceEnabled && hasLocation()) startGuard(NetService.REFRESH)
            } catch (_: Exception) {
                etSsid.setText(prefs.ssidPrefix, false)
                toast("无法保存 Wi-Fi 前缀")
            }
        }
    }

    private fun hidePassword() {
        if (etPass.transformationMethod !is PasswordTransformationMethod)
            findViewById<com.google.android.material.textfield.TextInputLayout>(R.id.passwordField)
                .findViewById<View>(com.google.android.material.R.id.text_input_end_icon).performClick()
    }

    private fun showAccount(index: Int) {
        updatingAccount = true
        editing = index
        val account = accounts.accounts.getOrNull(index)
        btnDelete.isEnabled = account != null
        etUser.setText(account?.username.orEmpty(), false)
        hidePassword()
        etPass.setText(account?.password.orEmpty())
        toggleOp.check(when (account?.operator) {
            1 -> R.id.btnOp1
            2 -> R.id.btnOp2
            3 -> R.id.btnOp3
            else -> R.id.btnOp0
        })
        updatingAccount = false
    }

    private fun deleteAccount() {
        if (editing !in accounts.accounts.indices) return
        MaterialAlertDialogBuilder(this).setTitle("删除选中的账号？")
            .setNegativeButton("取消", null)
            .setPositiveButton("删除") { _, _ ->
                val remaining = accounts.accounts.toMutableList()
                remaining.removeAt(editing)
                val next = minOf(editing, remaining.lastIndex)
                if (persist(AccountSettings(remaining, next))) {
                    bindChoices()
                    showAccount(next)
                    if (prefs.serviceEnabled && hasLocation()) startGuard(NetService.REFRESH)
                }
            }.show()
    }

    private fun saveForm(): Boolean {
        val user = etUser.text?.toString().orEmpty().trim()
        val pass = etPass.text?.toString().orEmpty()
        if (user.isEmpty() || pass.isBlank()) {
            toast("请填写学号和密码")
            return false
        }
        val op = when (toggleOp.checkedButtonId) {
            R.id.btnOp1 -> 1
            R.id.btnOp2 -> 2
            R.id.btnOp3 -> 3
            else -> 0
        }
        val account = Account(user, pass, op)
        val list = accounts.accounts.toMutableList()
        val matching = list.indexOfFirst { it.username.equals(user, true) && it.operator == op }
        val index = if (matching >= 0) matching else list.size
        if (index == list.size) list.add(account) else list[index] = account
        val prefix = etSsid.text?.toString().orEmpty().trim().ifEmpty { CampusWifi.DEFAULT_PREFIX }
        if (prefix.toByteArray(Charsets.UTF_8).size > 32 || prefix.any { it.isISOControl() }) {
            toast("请输入有效的 Wi-Fi 前缀（最多 32 字节）")
            return false
        }
        if (!persist(AccountSettings(list, index), prefix, swAuto.isChecked)) return false
        bindChoices()
        showAccount(index)
        return true
    }

    private fun persist(newSettings: AccountSettings, prefix: String = prefs.ssidPrefix,
                        auto: Boolean = prefs.autoLogin): Boolean {
        return try {
            prefs.save(newSettings, prefix, auto)
            accounts = newSettings
            true
        } catch (_: Exception) {
            toast("无法保存账号配置")
            false
        }
    }

    private fun connect() {
        if (NetService.manualPending || panelPending || addPending) return
        val prefix = prefs.ssidPrefix
        if (wifi.current(prefix) != null) {
            startManual()
            return
        }
        val scanned = wifi.choices()
        val nearby = scanned.filter { it.open && CampusWifi.matchPriority(it.ssid, prefix) > 0 }
            .sortedWith(compareByDescending<CampusWifi.Choice> { CampusWifi.matchPriority(it.ssid, prefix) }
                .thenByDescending { it.signal })
            .map { it.ssid }
        if (nearby.any(wifi::joinLegacy)) {
            startManual()
            return
        }
        val names = if (scanned.isEmpty()) CampusWifi.PREFERRED else nearby.take(4)
        if (names.isNotEmpty() && offerOpenWifi(names, false)) return
        startManual()
        openWifiSettings()
    }

    private fun startManual(target: String = "") {
        AppLog.info("正在连接 " + target.ifEmpty { "校园网 Wi-Fi" })
        startGuard(NetService.CONNECT, target)
    }

    private fun findWifi() {
        if (scanning || addPending || panelPending) return
        scanning = true
        btnWifi.isEnabled = false
        btnWifi.text = "正在读取…"
        val receiver = object : BroadcastReceiver() {
            override fun onReceive(context: Context, intent: Intent) { showWifiChoices() }
        }
        scanReceiver = receiver
        try {
            ContextCompat.registerReceiver(this, receiver, IntentFilter(WifiManager.SCAN_RESULTS_AVAILABLE_ACTION),
                ContextCompat.RECEIVER_NOT_EXPORTED)
            handler.postDelayed(finishScan, if (wifi.requestScan()) 2500 else 0)
        } catch (_: RuntimeException) {
            showWifiChoices()
        }
    }

    private fun finishWifiScan() {
        handler.removeCallbacks(finishScan)
        scanReceiver?.let { runCatching { unregisterReceiver(it) } }
        scanReceiver = null
        scanning = false
        btnWifi.text = "查找 Wi-Fi"
        btnWifi.isEnabled = !NetService.manualPending
    }

    private fun showWifiChoices() {
        if (!scanning) return
        finishWifiScan()
        if (isFinishing || isDestroyed || isChangingConfigurations) return
        val current = wifi.links().map { it.ssid }.toSet()
        val prefix = prefs.ssidPrefix
        val choices = wifi.choices().sortedWith(
            compareByDescending<CampusWifi.Choice> { it.ssid in current }
                .thenByDescending { CampusWifi.matchPriority(it.ssid, prefix) }
                .thenByDescending { it.signal })
        val dialog = MaterialAlertDialogBuilder(this).setTitle("附近的 Wi-Fi")
            .setNegativeButton("关闭", null)
            .setNeutralButton("系统 Wi-Fi") { _, _ -> openWifiSettings() }
        if (choices.isEmpty()) dialog.setMessage("暂未读取到网络，请确认 Wi-Fi 和定位已开启。")
        else dialog.setItems(choices.map { choice ->
            choice.ssid + when {
                choice.ssid in current -> "  ·  已连接"
                choice.open -> "  ·  开放"
                else -> "  ·  需要密码"
            }
        }.toTypedArray()) { _, index ->
            val choice = choices[index]
            if (choice.ssid !in current) {
                val campus = CampusWifi.matchPriority(choice.ssid, prefs.ssidPrefix) > 0
                if (campus && choice.open) {
                    try {
                        prefs.selectPrefix(choice.ssid)
                        etSsid.setText(choice.ssid, false)
                        bindChoices()
                    } catch (_: Exception) { toast("无法保存 Wi-Fi 前缀") }
                }
                val hasAccount = accounts.active?.password?.isNotBlank() == true
                val onlyJoin = !campus || !hasAccount
                if (choice.open && wifi.joinLegacy(choice.ssid)) {
                    if (!onlyJoin) startManual(choice.ssid)
                } else if (!choice.open || !offerOpenWifi(listOf(choice.ssid), onlyJoin, choice.ssid)) {
                    if (!onlyJoin) startManual(choice.ssid)
                    openWifiSettings()
                }
            }
        }
        dialog.show()
    }

    private fun offerOpenWifi(names: List<String>, onlyJoin: Boolean, target: String = ""): Boolean {
        if (Build.VERSION.SDK_INT < 30) return false
        return try {
            val networks = ArrayList(names.map { WifiNetworkSuggestion.Builder().setSsid(it).build() })
            val intent = Intent(Settings.ACTION_WIFI_ADD_NETWORKS)
                .putParcelableArrayListExtra(Settings.EXTRA_WIFI_NETWORK_LIST, networks)
            joinOnly = onlyJoin
            addTarget = target
            addNetworks.launch(intent)
            addPending = true
            true
        } catch (_: RuntimeException) {
            joinOnly = false
            addTarget = ""
            false
        }
    }

    private fun openWifiSettings() {
        if (panelPending || isFinishing) return
        panelPending = true
        toast("请在系统界面选择 Wi-Fi")
        val action = if (Build.VERSION.SDK_INT >= 29) Settings.Panel.ACTION_WIFI else Settings.ACTION_WIFI_SETTINGS
        try {
            wifiSettings.launch(Intent(action))
        } catch (_: android.content.ActivityNotFoundException) {
            wifiSettings.launch(Intent(Settings.ACTION_WIFI_SETTINGS))
        }
    }

    private fun startGuard(action: String, target: String = "") {
        try {
            val intent = Intent(this, NetService::class.java).setAction(action)
            if (target.isNotEmpty()) intent.putExtra(NetService.REQUESTED_SSID, target)
            startForegroundService(intent)
        } catch (e: RuntimeException) {
            AppLog.error("无法启动校园网连接：" + e.javaClass.simpleName)
            toast("无法启动校园网连接")
        }
    }

    private fun hasLocation() = checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION) ==
        PackageManager.PERMISSION_GRANTED

    private fun withWifiPermission(action: () -> Unit) {
        val need = mutableListOf<String>()
        if (!hasLocation()) {
            need += Manifest.permission.ACCESS_COARSE_LOCATION
            need += Manifest.permission.ACCESS_FINE_LOCATION
        }
        if (Build.VERSION.SDK_INT >= 33 &&
            checkSelfPermission(Manifest.permission.NEARBY_WIFI_DEVICES) != PackageManager.PERMISSION_GRANTED) {
            need += Manifest.permission.NEARBY_WIFI_DEVICES
        }
        if (Build.VERSION.SDK_INT >= 33 &&
            checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) {
            need += Manifest.permission.POST_NOTIFICATIONS
        }
        val proceed = {
            @Suppress("DEPRECATION")
            val locationOn = if (Build.VERSION.SDK_INT >= 28) getSystemService(LocationManager::class.java).isLocationEnabled
            else Settings.Secure.getInt(contentResolver, Settings.Secure.LOCATION_MODE, 0) != 0
            if (locationOn) action()
            else {
                toast("请开启系统定位，以识别校园网 Wi-Fi")
                startActivity(Intent(Settings.ACTION_LOCATION_SOURCE_SETTINGS))
            }
        }
        if (need.isEmpty()) proceed() else {
            pendingAfterPermission = proceed
            permissions.launch(need.toTypedArray())
        }
    }

    private fun refreshStatus() {
        if (isDestroyed) return
        val links = wifi.links()
        val campus = CampusWifi.selectLink(links, prefs.ssidPrefix)
        val link = campus ?: links.firstOrNull()
        val serviceState = NetService.state
        val manual = NetService.manualPending
        btnLogin.isEnabled = !manual
        btnLogin.text = if (manual) "连接中…" else "一键连接"
        etUser.isEnabled = !manual
        etSsid.isEnabled = !manual
        btnWifi.isEnabled = !manual && !scanning
        btnDelete.isEnabled = !manual && editing >= 0
        findViewById<MaterialButton>(R.id.btnSave).isEnabled = !manual
        val status = when {
            onlineLink == campus && campus != null && !manual && !prefs.serviceEnabled -> "已联网"
            serviceState != null && (manual || (campus != null && serviceState.link == campus)) -> serviceState.message
            campus == null && !hasLocation() -> "待授权读取 Wi-Fi"
            campus == null -> "等待校园网 Wi-Fi"
            campus.ipv4.isEmpty() -> "等待校园网 IP"
            onlineLink == campus -> "已联网"
            else -> "校园网待认证"
        }
        tvStatus.text = status
        dot.setBackgroundResource(when {
            status == "已联网" || status == "已认证" -> R.drawable.dot_green
            campus != null -> R.drawable.dot_amber
            else -> R.drawable.dot_gray
        })
        tvSub.text = link?.ssid.orEmpty().ifEmpty { "尚未连接" }
        tvIp.text = "IPv4  " + link?.ipv4.orEmpty().ifEmpty { "—" }
        if (campus != null && campus.ipv4.isNotEmpty() && !manual && !probing &&
            (serviceState?.link != campus || !prefs.serviceEnabled) &&
            (lastProbedLink != campus || SystemClock.elapsedRealtime() >= nextProbe)) {
            probing = true
            lastProbedLink = campus
            nextProbe = SystemClock.elapsedRealtime() + 12_000L
            Thread {
                val online = PortalClient(campus.network, campus.ipv4).probe()
                handler.post {
                    onlineLink = if (online) campus else null
                    if (online && wifi.current(prefs.ssidPrefix) == campus) {
                        tvStatus.text = "已联网"
                        dot.setBackgroundResource(R.drawable.dot_green)
                    }
                    probing = false
                }
            }.start()
        }
    }

    private fun toast(text: String) = Toast.makeText(this, text, Toast.LENGTH_SHORT).show()
}
