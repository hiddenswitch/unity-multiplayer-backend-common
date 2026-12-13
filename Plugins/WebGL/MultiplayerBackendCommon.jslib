mergeInto(LibraryManager.library, {
  HsMultiplayer_PublishDiagnostic__deps: ['$UTF8ToString'],
  HsMultiplayer_PublishDiagnostic: function(eventNamePtr, jsonPtr) {
    if (typeof window === 'undefined') return;
    try {
      var eventName = UTF8ToString(eventNamePtr) || 'appmana:multiplayer-diagnostic';
      var detail = JSON.parse(UTF8ToString(jsonPtr));
      window.__appmanaLastMultiplayerDiagnostic = detail;
      window.dispatchEvent(new CustomEvent(eventName, { detail: detail }));
    } catch (e) {}
  },

  $HsBrowserRtc: {
    target: '',
    api: '',
    guest: null,
    ice: { iceServers: [{ urls: ['stun:stun.l.google.com:19302'] }] },
    room: null,
    peers: {},
    pendingSignals: [],
    datagrams: [],
    datagramsEnabled: false,
    datagramQueueBytes: 16384,
    serverCursor: 0,
    localEmitSeq: 0,
    generation: 0,
    pollTimer: null,
    eventSource: null,

    emit: function(type, payload) {
      if (!HsBrowserRtc.target) return;
      var sendFn = typeof SendMessage === 'function'
        ? SendMessage
        : (typeof Module !== 'undefined' && typeof Module.SendMessage === 'function' ? Module.SendMessage : null);
      if (!sendFn) return;
      try {
        var jsonStr = typeof payload === 'string' ? payload : JSON.stringify(payload);
        var env = JSON.stringify({ id: ++HsBrowserRtc.localEmitSeq, type: type, json: jsonStr });
        sendFn(HsBrowserRtc.target, 'OnBrowserSignalingEvent', env);
      } catch (e) {}
    },

    request: async function(path, body) {
      var headers = { 'Content-Type': 'application/json' };
      if (HsBrowserRtc.guest && HsBrowserRtc.guest.token) {
        headers['Authorization'] = 'Bearer ' + HsBrowserRtc.guest.token;
      }
      var res = await fetch(HsBrowserRtc.api + path, {
        method: body === undefined ? 'GET' : 'POST',
        headers: headers,
        body: body === undefined ? undefined : JSON.stringify(body)
      });
      var text = await res.text();
      if (!res.ok) {
        var msg = text;
        try { var parsed = JSON.parse(text); if (parsed && parsed.error) msg = parsed.error; } catch (e) {}
        var err = new Error(msg || ('HTTP ' + res.status));
        err.status = res.status;
        throw err;
      }
      return text ? JSON.parse(text) : {};
    },

    connect: async function(target, apiUrl, displayName, secret) {
      HsBrowserRtc.disconnect();
      var gen = ++HsBrowserRtc.generation;
      HsBrowserRtc.target = target;
      HsBrowserRtc.api = apiUrl.replace(/\/+$/, '');
      try {
        var auth = await HsBrowserRtc.request('/guest', { name: displayName, secret: secret });
        if (gen !== HsBrowserRtc.generation) return;
        HsBrowserRtc.guest = { id: auth.id, token: auth.token, name: auth.name };
        if (auth.ice && auth.ice.iceServers) HsBrowserRtc.ice = auth.ice;
        HsBrowserRtc.serverCursor = typeof auth.nextCursor === 'number' ? auth.nextCursor : 0;
        HsBrowserRtc.emit('guest', auth);
        HsBrowserRtc.startEvents(gen);
      } catch (e) {
        if (gen === HsBrowserRtc.generation) {
          HsBrowserRtc.emit('error', e.message || 'Could not connect to multiplayer service.');
        }
      }
    },

    startEvents: function(gen) {
      if (gen !== HsBrowserRtc.generation || !HsBrowserRtc.guest) return;
      async function pollLoop() {
        if (gen !== HsBrowserRtc.generation || !HsBrowserRtc.guest) return;
        try {
          var poll = await HsBrowserRtc.request('/poll?cursor=' + HsBrowserRtc.serverCursor);
          if (gen !== HsBrowserRtc.generation) return;
          if (typeof poll.nextCursor === 'number') HsBrowserRtc.serverCursor = poll.nextCursor;
          if (Array.isArray(poll.events)) {
            for (var i = 0; i < poll.events.length; i++) {
              HsBrowserRtc.handleServerEvent(poll.events[i]);
            }
          }
        } catch (e) {}
        if (gen === HsBrowserRtc.generation) {
          HsBrowserRtc.pollTimer = setTimeout(pollLoop, 120);
        }
      }
      pollLoop();
    },

    handleServerEvent: function(ev) {
      if (!ev) return;
      var data = ev.data !== undefined ? ev.data : (ev.json ? JSON.parse(ev.json) : null);
      if (ev.type === 'room' || ev.type === 'start') {
        HsBrowserRtc.room = data;
        HsBrowserRtc.reconcilePeers();
        HsBrowserRtc.emit(ev.type, data);
      } else if (ev.type === 'signal') {
        HsBrowserRtc.onSignal(data);
      } else if (ev.type === 'queue') {
        HsBrowserRtc.emit('queue', data);
      } else if (ev.type === 'ended') {
        HsBrowserRtc.dropPeers();
        HsBrowserRtc.room = null;
        HsBrowserRtc.emit('ended', typeof data === 'string' ? data : (data && data.reason ? data.reason : 'ended'));
      } else if (ev.type === 'error' || ev.type === 'status') {
        HsBrowserRtc.emit(ev.type, typeof data === 'string' ? data : JSON.stringify(data));
      }
    },

    command: async function(path, payload) {
      try {
        var res = await HsBrowserRtc.request(path, payload || {});
        if (res && res.room) {
          HsBrowserRtc.room = res.room;
          HsBrowserRtc.reconcilePeers();
          HsBrowserRtc.emit(res.started ? 'start' : 'room', res.room);
        }
      } catch (e) {
        HsBrowserRtc.emit('error', e.message || 'Request failed.');
      }
    },

    reconcilePeers: function() {
      var room = HsBrowserRtc.room;
      var guest = HsBrowserRtc.guest;
      if (!room || !guest || !Array.isArray(room.members)) {
        HsBrowserRtc.dropPeers();
        return;
      }
      // Star topology centered on hostId so 2-8 players scale linearly (host has N-1 channels, guests have 1 channel to host).
      var isHost = room.hostId === guest.id;
      var wanted = {};
      for (var i = 0; i < room.members.length; i++) {
        var m = room.members[i];
        if (!m || m.id === guest.id) continue;
        if (isHost || m.id === room.hostId) {
          wanted[m.id] = m;
        }
      }
      Object.keys(HsBrowserRtc.peers).forEach(function(peerId) {
        if (!wanted[peerId] || HsBrowserRtc.peers[peerId].roomCode !== room.code) {
          HsBrowserRtc.disposePeer(HsBrowserRtc.peers[peerId]);
          delete HsBrowserRtc.peers[peerId];
        }
      });
      Object.keys(wanted).forEach(function(peerId) {
        var member = wanted[peerId];
        if (!HsBrowserRtc.peers[peerId]) {
          var peer = HsBrowserRtc.createPeer(member);
          // Deterministic offerer election prevents SDP glare.
          if (guest.id < peerId) {
            HsBrowserRtc.openChannelsAndOffer(peer);
          }
        } else {
          HsBrowserRtc.peers[peerId].slot = member.slot;
        }
      });
      if (HsBrowserRtc.pendingSignals.length) {
        var queued = HsBrowserRtc.pendingSignals.splice(0);
        queued.forEach(HsBrowserRtc.onSignal);
      }
    },

    createPeer: function(member) {
      var pc = new RTCPeerConnection({ iceServers: HsBrowserRtc.ice.iceServers || [] });
      var peer = {
        id: member.id,
        slot: member.slot,
        roomCode: HsBrowserRtc.room.code,
        pc: pc,
        control: null,
        fast: null,
        candidates: [],
        reportedConnected: false
      };
      HsBrowserRtc.peers[member.id] = peer;

      pc.onicecandidate = function(e) {
        if (!e.candidate || HsBrowserRtc.peers[peer.id] !== peer) return;
        HsBrowserRtc.request('/signal', {
          code: peer.roomCode,
          to: peer.id,
          kind: 'candidate',
          candidateJson: JSON.stringify(e.candidate.toJSON ? e.candidate.toJSON() : e.candidate)
        }).catch(function() {});
      };

      pc.ondatachannel = function(e) {
        HsBrowserRtc.bindChannel(peer, e.channel);
      };

      pc.onconnectionstatechange = function() {
        if (HsBrowserRtc.peers[peer.id] !== peer) return;
        if (pc.connectionState === 'connected') {
          HsBrowserRtc.checkPeerReady(peer);
        }
      };
      return peer;
    },

    bindChannel: function(peer, ch) {
      ch.binaryType = 'arraybuffer';
      if (ch.label === 'control') peer.control = ch;
      else if (ch.label === 'fast') peer.fast = ch;

      ch.onopen = function() {
        HsBrowserRtc.checkPeerReady(peer);
      };
      ch.onmessage = function(e) {
        if (typeof e.data === 'string') return;
        var bytes = new Uint8Array(e.data);
        if (!HsBrowserRtc.datagramsEnabled || bytes.length < 1 || bytes.length > 1400) return;
        if (HsBrowserRtc.datagrams.length >= 512) HsBrowserRtc.datagrams.shift();
        HsBrowserRtc.datagrams.push({ slot: peer.slot, data: bytes });
      };
    },

    checkPeerReady: function(peer) {
      if (peer.reportedConnected) return;
      if (peer.control && peer.control.readyState === 'open' && peer.fast && peer.fast.readyState === 'open') {
        peer.reportedConnected = true;
        HsBrowserRtc.request('/rooms/connected', { code: peer.roomCode, peerId: peer.id }).catch(function() {});
      }
    },

    openChannelsAndOffer: async function(peer) {
      try {
        HsBrowserRtc.bindChannel(peer, peer.pc.createDataChannel('control', { ordered: true }));
        HsBrowserRtc.bindChannel(peer, peer.pc.createDataChannel('fast', { ordered: false, maxPacketLifeTime: 120 }));
        var offer = await peer.pc.createOffer();
        if (HsBrowserRtc.peers[peer.id] !== peer) return;
        await peer.pc.setLocalDescription(offer);
        await HsBrowserRtc.request('/signal', {
          code: peer.roomCode,
          to: peer.id,
          kind: 'offer',
          sdp: peer.pc.localDescription.sdp
        });
      } catch (e) {}
    },

    onSignal: async function(msg) {
      if (!msg || !HsBrowserRtc.room || msg.code !== HsBrowserRtc.room.code) return;
      var peer = HsBrowserRtc.peers[msg.from];
      if (!peer) {
        if (HsBrowserRtc.pendingSignals.length < 64) HsBrowserRtc.pendingSignals.push(msg);
        return;
      }
      try {
        if (msg.kind === 'offer') {
          await peer.pc.setRemoteDescription({ type: 'offer', sdp: msg.sdp });
          await HsBrowserRtc.flushCandidates(peer);
          var answer = await peer.pc.createAnswer();
          await peer.pc.setLocalDescription(answer);
          await HsBrowserRtc.request('/signal', {
            code: peer.roomCode,
            to: peer.id,
            kind: 'answer',
            sdp: peer.pc.localDescription.sdp
          });
        } else if (msg.kind === 'answer') {
          if (peer.pc.signalingState === 'have-local-offer') {
            await peer.pc.setRemoteDescription({ type: 'answer', sdp: msg.sdp });
            await HsBrowserRtc.flushCandidates(peer);
          }
        } else if (msg.kind === 'candidate' && msg.candidateJson) {
          var cand = JSON.parse(msg.candidateJson);
          if (peer.pc.remoteDescription && peer.pc.remoteDescription.type) {
            await peer.pc.addIceCandidate(cand);
          } else {
            peer.candidates.push(cand);
          }
        }
      } catch (e) {}
    },

    flushCandidates: async function(peer) {
      while (peer.candidates.length > 0) {
        var c = peer.candidates.shift();
        try { await peer.pc.addIceCandidate(c); } catch (e) {}
      }
    },

    disposePeer: function(peer) {
      if (!peer) return;
      try { if (peer.control) peer.control.close(); } catch (e) {}
      try { if (peer.fast) peer.fast.close(); } catch (e) {}
      try { if (peer.pc) peer.pc.close(); } catch (e) {}
    },

    dropPeers: function() {
      Object.keys(HsBrowserRtc.peers).forEach(function(id) {
        HsBrowserRtc.disposePeer(HsBrowserRtc.peers[id]);
      });
      HsBrowserRtc.peers = {};
      HsBrowserRtc.pendingSignals = [];
      HsBrowserRtc.datagrams = [];
    },

    disconnect: function() {
      HsBrowserRtc.generation++;
      if (HsBrowserRtc.pollTimer) {
        clearTimeout(HsBrowserRtc.pollTimer);
        HsBrowserRtc.pollTimer = null;
      }
      HsBrowserRtc.dropPeers();
      HsBrowserRtc.room = null;
      HsBrowserRtc.guest = null;
      HsBrowserRtc.serverCursor = 0;
      HsBrowserRtc.datagramsEnabled = false;
    }
  },

  HsRtc_Connect__deps: ['$HsBrowserRtc', '$UTF8ToString'],
  HsRtc_Connect: function(targetPtr, apiPtr, namePtr, secretPtr) {
    HsBrowserRtc.connect(
      UTF8ToString(targetPtr),
      UTF8ToString(apiPtr),
      UTF8ToString(namePtr),
      UTF8ToString(secretPtr)
    );
  },

  HsRtc_Command__deps: ['$HsBrowserRtc', '$UTF8ToString'],
  HsRtc_Command: function(pathPtr, jsonPtr) {
    var payload = {};
    try { payload = JSON.parse(UTF8ToString(jsonPtr)); } catch (e) {}
    HsBrowserRtc.command(UTF8ToString(pathPtr), payload);
  },

  HsRtc_Disconnect__deps: ['$HsBrowserRtc'],
  HsRtc_Disconnect: function() {
    HsBrowserRtc.disconnect();
  },

  HsRtc_DatagramsOpen__deps: ['$HsBrowserRtc'],
  HsRtc_DatagramsOpen: function() {
    HsBrowserRtc.datagrams = [];
    HsBrowserRtc.datagramsEnabled = true;
  },

  HsRtc_DatagramsClose__deps: ['$HsBrowserRtc'],
  HsRtc_DatagramsClose: function() {
    HsBrowserRtc.datagramsEnabled = false;
    HsBrowserRtc.datagrams = [];
  },

  HsRtc_DatagramReceive__deps: ['$HsBrowserRtc'],
  HsRtc_DatagramReceive: function(destination, capacity, remoteSlotPtr) {
    var packet = HsBrowserRtc.datagrams.shift();
    if (!packet) return 0;
    if (packet.data.length > capacity) return -1;
    HEAPU8.set(packet.data, destination);
    HEAP32[remoteSlotPtr >> 2] = packet.slot;
    return packet.data.length;
  },

  HsRtc_DatagramSend__deps: ['$HsBrowserRtc'],
  HsRtc_DatagramSend: function(remoteSlot, dataPtr, length, reliable) {
    var room = HsBrowserRtc.room;
    if (!HsBrowserRtc.datagramsEnabled || !room || length < 1 || length > 1400) return 0;
    var member = null;
    for (var i = 0; i < room.members.length; i++) {
      if (room.members[i] && room.members[i].slot === remoteSlot) {
        member = room.members[i];
        break;
      }
    }
    if (!member) return 0;
    var peer = HsBrowserRtc.peers[member.id];
    var ch = peer && (reliable ? peer.control : peer.fast);
    if ((!ch || ch.readyState !== 'open') && peer && peer.control && peer.control.readyState === 'open') {
      ch = peer.control;
    }
    if (!ch || ch.readyState !== 'open' || (ch.bufferedAmount + length) > HsBrowserRtc.datagramQueueBytes) {
      return 0;
    }
    try {
      var slice = HEAPU8.slice(dataPtr, dataPtr + length);
      ch.send(slice.buffer);
      return 1;
    } catch (e) {
      return 0;
    }
  }
});
