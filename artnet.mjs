// Adapted from sinedied/dmx-hue lib/artnet.js. Unicast ArtDMX only.
import dgram from 'node:dgram';
export function listen(host, source, universe, start, callback, port=6454) {
  const socket = dgram.createSocket({type:'udp4',reuseAddr:true});
  socket.on('message',(message,peer)=>{
    if(peer.address!==source || message.length<18) return;

      const header = message.toString('utf8', 0, 8);
      const opcode = message.readUInt16LE(8);
      const version = message.readUInt16BE(10);

      if (header !== 'Art-Net\0' || version < 14) {
        return;
      }

      if (opcode === 0x5000) {
        // Deserialize DMX data
        const sequence = message.readUInt8(12);
        const physical = message.readUInt8(13);
        const received = message.readUInt16LE(14);
        const length = message.readUInt16BE(16);

        if(received!==universe || length>512 || length<start+6 || message.length<18+length) return;
        callback([...message.subarray(17+start,24+start)]);
      }
  });
  return socket.bind(port,host);
}
