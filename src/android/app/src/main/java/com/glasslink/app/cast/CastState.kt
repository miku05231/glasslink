package com.glasslink.app.cast

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update

data class CastStatus(
    val running: Boolean = false,
    val waiting: Boolean = false,
    val clientConnected: Boolean = false,
    val ip: String = "",
    val port: Int = 45833,
    val pin: String = "",
    val error: String? = null
)

object CastState {
    private val _state = MutableStateFlow(CastStatus())
    val state: StateFlow<CastStatus> = _state

    fun update(block: (CastStatus) -> CastStatus) {
        _state.update(block)
    }

    fun reset() {
        _state.value = CastStatus()
    }
}
