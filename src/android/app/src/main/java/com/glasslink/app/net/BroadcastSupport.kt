package com.glasslink.app.net

import android.content.Context
import android.net.wifi.WifiManager
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface
import java.util.Collections

internal fun acquireLanMulticastLock(context: Context?, tag: String): WifiManager.MulticastLock? {
    if (context == null) return null
    return try {
        val wifi = context.applicationContext.getSystemService(Context.WIFI_SERVICE) as? WifiManager
        wifi?.createMulticastLock(tag)?.also {
            it.setReferenceCounted(false)
            it.acquire()
        }
    } catch (_: Throwable) {
        null
    }
}

internal fun releaseLanMulticastLock(lock: WifiManager.MulticastLock?) {
    try {
        if (lock?.isHeld == true) lock.release()
    } catch (_: Throwable) {
    }
}

internal fun lanBroadcastTargets(): List<InetAddress> {
    val targets = LinkedHashSet<InetAddress>()
    try {
        targets.add(InetAddress.getByName("255.255.255.255"))
    } catch (_: Throwable) {
    }
    try {
        for (network in Collections.list(NetworkInterface.getNetworkInterfaces())) {
            if (!network.isUp || network.isLoopback) continue
            for (ia in network.interfaceAddresses) {
                val broadcast = ia.broadcast
                if (broadcast is Inet4Address && !broadcast.isLoopbackAddress) {
                    targets.add(broadcast)
                }
            }
        }
    } catch (_: Throwable) {
    }
    return targets.toList()
}
