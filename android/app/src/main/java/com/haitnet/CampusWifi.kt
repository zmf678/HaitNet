package com.haitnet

import android.Manifest
import android.content.pm.PackageManager
import android.content.Context
import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.net.wifi.WifiConfiguration
import android.net.wifi.WifiInfo
import android.net.wifi.WifiManager
import android.os.Build
import java.net.Inet4Address
import java.util.concurrent.ConcurrentHashMap

internal class CampusWifi(private val context: Context, private val onChange: () -> Unit) {
    companion object {
        const val DEFAULT_PREFIX = "HAIT-Student"
        val PREFERRED = listOf("HAIT-Student-5G-13", "HAIT-Student")
        private val student = Regex("^HAIT-Student(?:-(?:5G-)?[0-9]+)?$", RegexOption.IGNORE_CASE)

        fun matchPriority(ssid: String, prefix: String): Int {
            if (ssid.isEmpty()) return 0
            val studentSsid = student.matches(ssid)
            val preferred = when {
                prefix.isBlank() -> false
                prefix.equals(DEFAULT_PREFIX, true) -> studentSsid
                student.matches(prefix) -> ssid.equals(prefix, true)
                else -> ssid.startsWith(prefix, ignoreCase = true)
            }
            return when {
                preferred -> 2
                studentSsid -> 1
                else -> 0
            }
        }

        fun selectLink(links: List<Link>, prefix: String, target: String = ""): Link? = links
            .filter { matchPriority(it.ssid, prefix) > 0 && (target.isEmpty() || it.ssid.equals(target, true)) }
            .maxWithOrNull(compareBy<Link> { it.ipv4.isNotEmpty() }.thenBy { matchPriority(it.ssid, prefix) })
    }

    data class Link(val network: Network, val ssid: String, val ipv4: String)
    data class Choice(val ssid: String, val open: Boolean, val signal: Int)

    private val cm = context.getSystemService(ConnectivityManager::class.java)
    private val wifi = context.applicationContext.getSystemService(WifiManager::class.java)
    private val names = ConcurrentHashMap<Network, String>()
    private var callback: ConnectivityManager.NetworkCallback? = null

    fun start() {
        if (callback != null) return
        val listener = if (Build.VERSION.SDK_INT >= 31) {
            object : ConnectivityManager.NetworkCallback(FLAG_INCLUDE_LOCATION_INFO) {
                override fun onCapabilitiesChanged(network: Network, caps: NetworkCapabilities) = changed(network, caps)
                override fun onLinkPropertiesChanged(network: Network, properties: LinkProperties) = onChange()
                override fun onLost(network: Network) = lost(network)
            }
        } else {
            object : ConnectivityManager.NetworkCallback() {
                override fun onAvailable(network: Network) = onChange()
                override fun onCapabilitiesChanged(network: Network, caps: NetworkCapabilities) = changed(network, caps)
                override fun onLinkPropertiesChanged(network: Network, properties: LinkProperties) = onChange()
                override fun onLost(network: Network) = lost(network)
            }
        }
        try {
            cm.registerNetworkCallback(NetworkRequest.Builder()
                .addTransportType(NetworkCapabilities.TRANSPORT_WIFI).build(), listener)
            callback = listener
        } catch (e: RuntimeException) {
            AppLog.warn("Wi-Fi 监听未启动：" + e.javaClass.simpleName)
        }
    }

    fun close() {
        callback?.let { cm.unregisterNetworkCallback(it) }
        callback = null
        names.clear()
    }

    private fun changed(network: Network, caps: NetworkCapabilities) {
        if (Build.VERSION.SDK_INT >= 29) {
            val name = ssid(caps.transportInfo as? WifiInfo)
            if (name.isNotEmpty()) names[network] = name else names.remove(network)
        }
        onChange()
    }

    private fun lost(network: Network) {
        names.remove(network)
        onChange()
    }

    @Suppress("DEPRECATION")
    fun links(): List<Link> {
        val networks = cm.allNetworks.filter { network ->
            val caps = cm.getNetworkCapabilities(network)
            caps?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true &&
                !caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
        }
        val primary = if (networks.size == 1) ssid(wifi.connectionInfo) else ""
        return networks.map { network ->
            val ip = cm.getLinkProperties(network)?.linkAddresses?.map { it.address }
                ?.firstOrNull { it is Inet4Address && !it.isLinkLocalAddress && !it.isLoopbackAddress }
                ?.hostAddress.orEmpty()
            Link(network, names[network] ?: primary, ip)
        }
    }

    fun current(prefix: String, target: String = ""): Link? = selectLink(links(), prefix, target)

    private fun ssid(info: WifiInfo?) = info?.ssid.orEmpty().trim('"').takeUnless {
        it.equals("<unknown ssid>", true)
    }.orEmpty()

    @Suppress("DEPRECATION")
    fun requestScan(): Boolean {
        return try { wifi.isWifiEnabled && wifi.startScan() } catch (_: SecurityException) { false }
    }

    @Suppress("DEPRECATION")
    fun choices(): List<Choice> = try {
        wifi.scanResults.asSequence().filter { it.SSID.isNotBlank() }
            .sortedByDescending { it.level }.map { result ->
                val secure = Regex("PSK|SAE|EAP|WEP|OWE|WAPI|DPP").containsMatchIn(result.capabilities)
                Choice(result.SSID, !secure, result.level)
            }.distinctBy { it.ssid }.toList()
    } catch (_: SecurityException) { emptyList() }

    @Suppress("DEPRECATION")
    fun joinLegacy(chosen: String): Boolean {
        if (Build.VERSION.SDK_INT >= 29 || !wifi.isWifiEnabled ||
            context.checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION) != PackageManager.PERMISSION_GRANTED) return false
        return try {
            val quoted = "\"$chosen\""
            val saved = wifi.configuredNetworks.firstOrNull { it.SSID == quoted }?.networkId
            val id = saved ?: wifi.addNetwork(WifiConfiguration().apply {
                SSID = quoted
                allowedKeyManagement.set(WifiConfiguration.KeyMgmt.NONE)
            })
            id >= 0 && wifi.enableNetwork(id, true) && wifi.reconnect()
        } catch (_: RuntimeException) {
            false
        }
    }
}
