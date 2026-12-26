var ro="160",ni={LEFT:0,MIDDLE:1,RIGHT:2,ROTATE:0,DOLLY:1,PAN:2},ii={ROTATE:0,PAN:1,DOLLY_PAN:2,DOLLY_ROTATE:3},mu=0,Yo=1,xu=2;var Ed=1,gu=2,Cn=3,Fn=0,kt=1,Ut=2;var In=0,Li=1,$s=2,$o=3,jo=4,yu=5,Yn=100,Su=101,bu=102,Ko=103,Jo=104,Cu=200,Eu=201,vu=202,_u=203,va=204,_a=205,Mu=206,Au=207,wu=208,Tu=209,Ru=210,Bu=211,Du=212,Lu=213,Iu=214,Pu=0,Fu=1,Nu=2,js=3,Uu=4,Ou=5,ku=6,Hu=7,ao=0,Gu=1,zu=2,Pn=0,Vu=1,Wu=2,qu=3,Xu=4,Yu=5,$u=6;var vd=300,Fi=301,Ni=302,Ma=303,Aa=304,vr=306,Ui=1e3,nn=1001,wa=1002,lt=1003,Zo=1004;var Xr=1005;var gt=1006,ju=1007;var Zn=1008;var Kt=1009,Ku=1010,Ju=1011,oo=1012,_d=1013,Dn=1014,Ln=1015,ns=1016,Md=1017,Ad=1018,jn=1020,Zu=1021,yt=1023,Qu=1024,eh=1025,Kn=1026,Oi=1027,lo=1028,wd=1029,th=1030,Td=1031,Rd=1033,Yr=33776,$r=33777,jr=33778,Kr=33779,Qo=35840,el=35841,tl=35842,nl=35843,Bd=36196,il=37492,sl=37496,rl=37808,al=37809,ol=37810,ll=37811,dl=37812,cl=37813,ul=37814,hl=37815,pl=37816,fl=37817,ml=37818,xl=37819,gl=37820,yl=37821,Jr=36492,Sl=36494,bl=36495,nh=36283,Cl=36284,El=36285,vl=36286;var Ks=2300,Js=2301,Zr=2302,_l=2400,Ml=2401,Al=2402;var Dd=3e3,Jn=3001,ih=3200,sh=3201,Ld=0,rh=1,jt="",bt="srgb",sn="srgb-linear",co="display-p3",_r="display-p3-linear",Zs="linear",et="srgb",Qs="rec709",er="p3";var ui=7680;var wl=519,ah=512,oh=513,lh=514,Id=515,dh=516,ch=517,uh=518,hh=519,Tl=35044;var Rl="300 es",Ta=1035,En=2e3,tr=2001,un=class{addEventListener(e,t){this._listeners===void 0&&(this._listeners={});let n=this._listeners;n[e]===void 0&&(n[e]=[]),n[e].indexOf(t)===-1&&n[e].push(t)}hasEventListener(e,t){if(this._listeners===void 0)return!1;let n=this._listeners;return n[e]!==void 0&&n[e].indexOf(t)!==-1}removeEventListener(e,t){if(this._listeners===void 0)return;let s=this._listeners[e];if(s!==void 0){let r=s.indexOf(t);r!==-1&&s.splice(r,1)}}dispatchEvent(e){if(this._listeners===void 0)return;let n=this._listeners[e.type];if(n!==void 0){e.target=this;let s=n.slice(0);for(let r=0,a=s.length;r<a;r++)s[r].call(this,e);e.target=null}}},Et=["00","01","02","03","04","05","06","07","08","09","0a","0b","0c","0d","0e","0f","10","11","12","13","14","15","16","17","18","19","1a","1b","1c","1d","1e","1f","20","21","22","23","24","25","26","27","28","29","2a","2b","2c","2d","2e","2f","30","31","32","33","34","35","36","37","38","39","3a","3b","3c","3d","3e","3f","40","41","42","43","44","45","46","47","48","49","4a","4b","4c","4d","4e","4f","50","51","52","53","54","55","56","57","58","59","5a","5b","5c","5d","5e","5f","60","61","62","63","64","65","66","67","68","69","6a","6b","6c","6d","6e","6f","70","71","72","73","74","75","76","77","78","79","7a","7b","7c","7d","7e","7f","80","81","82","83","84","85","86","87","88","89","8a","8b","8c","8d","8e","8f","90","91","92","93","94","95","96","97","98","99","9a","9b","9c","9d","9e","9f","a0","a1","a2","a3","a4","a5","a6","a7","a8","a9","aa","ab","ac","ad","ae","af","b0","b1","b2","b3","b4","b5","b6","b7","b8","b9","ba","bb","bc","bd","be","bf","c0","c1","c2","c3","c4","c5","c6","c7","c8","c9","ca","cb","cc","cd","ce","cf","d0","d1","d2","d3","d4","d5","d6","d7","d8","d9","da","db","dc","dd","de","df","e0","e1","e2","e3","e4","e5","e6","e7","e8","e9","ea","eb","ec","ed","ee","ef","f0","f1","f2","f3","f4","f5","f6","f7","f8","f9","fa","fb","fc","fd","fe","ff"],Bl=1234567,Zi=Math.PI/180,is=180/Math.PI;function zi(){let i=Math.random()*4294967295|0,e=Math.random()*4294967295|0,t=Math.random()*4294967295|0,n=Math.random()*4294967295|0;return(Et[i&255]+Et[i>>8&255]+Et[i>>16&255]+Et[i>>24&255]+"-"+Et[e&255]+Et[e>>8&255]+"-"+Et[e>>16&15|64]+Et[e>>24&255]+"-"+Et[t&63|128]+Et[t>>8&255]+"-"+Et[t>>16&255]+Et[t>>24&255]+Et[n&255]+Et[n>>8&255]+Et[n>>16&255]+Et[n>>24&255]).toLowerCase()}function _t(i,e,t){return Math.max(e,Math.min(t,i))}function uo(i,e){return(i%e+e)%e}function ph(i,e,t,n,s){return n+(i-e)*(s-n)/(t-e)}function fh(i,e,t){return i!==e?(t-i)/(e-i):0}function Qi(i,e,t){return(1-t)*i+t*e}function mh(i,e,t,n){return Qi(i,e,1-Math.exp(-t*n))}function xh(i,e=1){return e-Math.abs(uo(i,e*2)-e)}function gh(i,e,t){return i<=e?0:i>=t?1:(i=(i-e)/(t-e),i*i*(3-2*i))}function yh(i,e,t){return i<=e?0:i>=t?1:(i=(i-e)/(t-e),i*i*i*(i*(i*6-15)+10))}function Sh(i,e){return i+Math.floor(Math.random()*(e-i+1))}function bh(i,e){return i+Math.random()*(e-i)}function Ch(i){return i*(.5-Math.random())}function Eh(i){i!==void 0&&(Bl=i);let e=Bl+=1831565813;return e=Math.imul(e^e>>>15,e|1),e^=e+Math.imul(e^e>>>7,e|61),((e^e>>>14)>>>0)/4294967296}function vh(i){return i*Zi}function _h(i){return i*is}function Ra(i){return(i&i-1)===0&&i!==0}function Mh(i){return Math.pow(2,Math.ceil(Math.log(i)/Math.LN2))}function nr(i){return Math.pow(2,Math.floor(Math.log(i)/Math.LN2))}function Ah(i,e,t,n,s){let r=Math.cos,a=Math.sin,o=r(t/2),l=a(t/2),d=r((e+n)/2),c=a((e+n)/2),h=r((e-n)/2),u=a((e-n)/2),p=r((n-e)/2),x=a((n-e)/2);switch(s){case"XYX":i.set(o*c,l*h,l*u,o*d);break;case"YZY":i.set(l*u,o*c,l*h,o*d);break;case"ZXZ":i.set(l*h,l*u,o*c,o*d);break;case"XZX":i.set(o*c,l*x,l*p,o*d);break;case"YXY":i.set(l*p,o*c,l*x,o*d);break;case"ZYZ":i.set(l*x,l*p,o*c,o*d);break;default:console.warn("THREE.MathUtils: .setQuaternionFromProperEuler() encountered an unknown order: "+s)}}function Ti(i,e){switch(e.constructor){case Float32Array:return i;case Uint32Array:return i/4294967295;case Uint16Array:return i/65535;case Uint8Array:return i/255;case Int32Array:return Math.max(i/2147483647,-1);case Int16Array:return Math.max(i/32767,-1);case Int8Array:return Math.max(i/127,-1);default:throw new Error("Invalid component type.")}}function Bt(i,e){switch(e.constructor){case Float32Array:return i;case Uint32Array:return Math.round(i*4294967295);case Uint16Array:return Math.round(i*65535);case Uint8Array:return Math.round(i*255);case Int32Array:return Math.round(i*2147483647);case Int16Array:return Math.round(i*32767);case Int8Array:return Math.round(i*127);default:throw new Error("Invalid component type.")}}var Pd={DEG2RAD:Zi,RAD2DEG:is,generateUUID:zi,clamp:_t,euclideanModulo:uo,mapLinear:ph,inverseLerp:fh,lerp:Qi,damp:mh,pingpong:xh,smoothstep:gh,smootherstep:yh,randInt:Sh,randFloat:bh,randFloatSpread:Ch,seededRandom:Eh,degToRad:vh,radToDeg:_h,isPowerOfTwo:Ra,ceilPowerOfTwo:Mh,floorPowerOfTwo:nr,setQuaternionFromProperEuler:Ah,normalize:Bt,denormalize:Ti},we=class i{constructor(e=0,t=0){i.prototype.isVector2=!0,this.x=e,this.y=t}get width(){return this.x}set width(e){this.x=e}get height(){return this.y}set height(e){this.y=e}set(e,t){return this.x=e,this.y=t,this}setScalar(e){return this.x=e,this.y=e,this}setX(e){return this.x=e,this}setY(e){return this.y=e,this}setComponent(e,t){switch(e){case 0:this.x=t;break;case 1:this.y=t;break;default:throw new Error("index is out of range: "+e)}return this}getComponent(e){switch(e){case 0:return this.x;case 1:return this.y;default:throw new Error("index is out of range: "+e)}}clone(){return new this.constructor(this.x,this.y)}copy(e){return this.x=e.x,this.y=e.y,this}add(e){return this.x+=e.x,this.y+=e.y,this}addScalar(e){return this.x+=e,this.y+=e,this}addVectors(e,t){return this.x=e.x+t.x,this.y=e.y+t.y,this}addScaledVector(e,t){return this.x+=e.x*t,this.y+=e.y*t,this}sub(e){return this.x-=e.x,this.y-=e.y,this}subScalar(e){return this.x-=e,this.y-=e,this}subVectors(e,t){return this.x=e.x-t.x,this.y=e.y-t.y,this}multiply(e){return this.x*=e.x,this.y*=e.y,this}multiplyScalar(e){return this.x*=e,this.y*=e,this}divide(e){return this.x/=e.x,this.y/=e.y,this}divideScalar(e){return this.multiplyScalar(1/e)}applyMatrix3(e){let t=this.x,n=this.y,s=e.elements;return this.x=s[0]*t+s[3]*n+s[6],this.y=s[1]*t+s[4]*n+s[7],this}min(e){return this.x=Math.min(this.x,e.x),this.y=Math.min(this.y,e.y),this}max(e){return this.x=Math.max(this.x,e.x),this.y=Math.max(this.y,e.y),this}clamp(e,t){return this.x=Math.max(e.x,Math.min(t.x,this.x)),this.y=Math.max(e.y,Math.min(t.y,this.y)),this}clampScalar(e,t){return this.x=Math.max(e,Math.min(t,this.x)),this.y=Math.max(e,Math.min(t,this.y)),this}clampLength(e,t){let n=this.length();return this.divideScalar(n||1).multiplyScalar(Math.max(e,Math.min(t,n)))}floor(){return this.x=Math.floor(this.x),this.y=Math.floor(this.y),this}ceil(){return this.x=Math.ceil(this.x),this.y=Math.ceil(this.y),this}round(){return this.x=Math.round(this.x),this.y=Math.round(this.y),this}roundToZero(){return this.x=Math.trunc(this.x),this.y=Math.trunc(this.y),this}negate(){return this.x=-this.x,this.y=-this.y,this}dot(e){return this.x*e.x+this.y*e.y}cross(e){return this.x*e.y-this.y*e.x}lengthSq(){return this.x*this.x+this.y*this.y}length(){return Math.sqrt(this.x*this.x+this.y*this.y)}manhattanLength(){return Math.abs(this.x)+Math.abs(this.y)}normalize(){return this.divideScalar(this.length()||1)}angle(){return Math.atan2(-this.y,-this.x)+Math.PI}angleTo(e){let t=Math.sqrt(this.lengthSq()*e.lengthSq());if(t===0)return Math.PI/2;let n=this.dot(e)/t;return Math.acos(_t(n,-1,1))}distanceTo(e){return Math.sqrt(this.distanceToSquared(e))}distanceToSquared(e){let t=this.x-e.x,n=this.y-e.y;return t*t+n*n}manhattanDistanceTo(e){return Math.abs(this.x-e.x)+Math.abs(this.y-e.y)}setLength(e){return this.normalize().multiplyScalar(e)}lerp(e,t){return this.x+=(e.x-this.x)*t,this.y+=(e.y-this.y)*t,this}lerpVectors(e,t,n){return this.x=e.x+(t.x-e.x)*n,this.y=e.y+(t.y-e.y)*n,this}equals(e){return e.x===this.x&&e.y===this.y}fromArray(e,t=0){return this.x=e[t],this.y=e[t+1],this}toArray(e=[],t=0){return e[t]=this.x,e[t+1]=this.y,e}fromBufferAttribute(e,t){return this.x=e.getX(t),this.y=e.getY(t),this}rotateAround(e,t){let n=Math.cos(t),s=Math.sin(t),r=this.x-e.x,a=this.y-e.y;return this.x=r*n-a*s+e.x,this.y=r*s+a*n+e.y,this}random(){return this.x=Math.random(),this.y=Math.random(),this}*[Symbol.iterator](){yield this.x,yield this.y}},Oe=class i{constructor(e,t,n,s,r,a,o,l,d){i.prototype.isMatrix3=!0,this.elements=[1,0,0,0,1,0,0,0,1],e!==void 0&&this.set(e,t,n,s,r,a,o,l,d)}set(e,t,n,s,r,a,o,l,d){let c=this.elements;return c[0]=e,c[1]=s,c[2]=o,c[3]=t,c[4]=r,c[5]=l,c[6]=n,c[7]=a,c[8]=d,this}identity(){return this.set(1,0,0,0,1,0,0,0,1),this}copy(e){let t=this.elements,n=e.elements;return t[0]=n[0],t[1]=n[1],t[2]=n[2],t[3]=n[3],t[4]=n[4],t[5]=n[5],t[6]=n[6],t[7]=n[7],t[8]=n[8],this}extractBasis(e,t,n){return e.setFromMatrix3Column(this,0),t.setFromMatrix3Column(this,1),n.setFromMatrix3Column(this,2),this}setFromMatrix4(e){let t=e.elements;return this.set(t[0],t[4],t[8],t[1],t[5],t[9],t[2],t[6],t[10]),this}multiply(e){return this.multiplyMatrices(this,e)}premultiply(e){return this.multiplyMatrices(e,this)}multiplyMatrices(e,t){let n=e.elements,s=t.elements,r=this.elements,a=n[0],o=n[3],l=n[6],d=n[1],c=n[4],h=n[7],u=n[2],p=n[5],x=n[8],g=s[0],m=s[3],f=s[6],_=s[1],y=s[4],M=s[7],B=s[2],T=s[5],A=s[8];return r[0]=a*g+o*_+l*B,r[3]=a*m+o*y+l*T,r[6]=a*f+o*M+l*A,r[1]=d*g+c*_+h*B,r[4]=d*m+c*y+h*T,r[7]=d*f+c*M+h*A,r[2]=u*g+p*_+x*B,r[5]=u*m+p*y+x*T,r[8]=u*f+p*M+x*A,this}multiplyScalar(e){let t=this.elements;return t[0]*=e,t[3]*=e,t[6]*=e,t[1]*=e,t[4]*=e,t[7]*=e,t[2]*=e,t[5]*=e,t[8]*=e,this}determinant(){let e=this.elements,t=e[0],n=e[1],s=e[2],r=e[3],a=e[4],o=e[5],l=e[6],d=e[7],c=e[8];return t*a*c-t*o*d-n*r*c+n*o*l+s*r*d-s*a*l}invert(){let e=this.elements,t=e[0],n=e[1],s=e[2],r=e[3],a=e[4],o=e[5],l=e[6],d=e[7],c=e[8],h=c*a-o*d,u=o*l-c*r,p=d*r-a*l,x=t*h+n*u+s*p;if(x===0)return this.set(0,0,0,0,0,0,0,0,0);let g=1/x;return e[0]=h*g,e[1]=(s*d-c*n)*g,e[2]=(o*n-s*a)*g,e[3]=u*g,e[4]=(c*t-s*l)*g,e[5]=(s*r-o*t)*g,e[6]=p*g,e[7]=(n*l-d*t)*g,e[8]=(a*t-n*r)*g,this}transpose(){let e,t=this.elements;return e=t[1],t[1]=t[3],t[3]=e,e=t[2],t[2]=t[6],t[6]=e,e=t[5],t[5]=t[7],t[7]=e,this}getNormalMatrix(e){return this.setFromMatrix4(e).invert().transpose()}transposeIntoArray(e){let t=this.elements;return e[0]=t[0],e[1]=t[3],e[2]=t[6],e[3]=t[1],e[4]=t[4],e[5]=t[7],e[6]=t[2],e[7]=t[5],e[8]=t[8],this}setUvTransform(e,t,n,s,r,a,o){let l=Math.cos(r),d=Math.sin(r);return this.set(n*l,n*d,-n*(l*a+d*o)+a+e,-s*d,s*l,-s*(-d*a+l*o)+o+t,0,0,1),this}scale(e,t){return this.premultiply(Qr.makeScale(e,t)),this}rotate(e){return this.premultiply(Qr.makeRotation(-e)),this}translate(e,t){return this.premultiply(Qr.makeTranslation(e,t)),this}makeTranslation(e,t){return e.isVector2?this.set(1,0,e.x,0,1,e.y,0,0,1):this.set(1,0,e,0,1,t,0,0,1),this}makeRotation(e){let t=Math.cos(e),n=Math.sin(e);return this.set(t,-n,0,n,t,0,0,0,1),this}makeScale(e,t){return this.set(e,0,0,0,t,0,0,0,1),this}equals(e){let t=this.elements,n=e.elements;for(let s=0;s<9;s++)if(t[s]!==n[s])return!1;return!0}fromArray(e,t=0){for(let n=0;n<9;n++)this.elements[n]=e[n+t];return this}toArray(e=[],t=0){let n=this.elements;return e[t]=n[0],e[t+1]=n[1],e[t+2]=n[2],e[t+3]=n[3],e[t+4]=n[4],e[t+5]=n[5],e[t+6]=n[6],e[t+7]=n[7],e[t+8]=n[8],e}clone(){return new this.constructor().fromArray(this.elements)}},Qr=new Oe;function Fd(i){for(let e=i.length-1;e>=0;--e)if(i[e]>=65535)return!0;return!1}function ir(i){return document.createElementNS("http://www.w3.org/1999/xhtml",i)}function wh(){let i=ir("canvas");return i.style.display="block",i}var Dl={};function es(i){i in Dl||(Dl[i]=!0,console.warn(i))}var Ll=new Oe().set(.8224621,.177538,0,.0331941,.9668058,0,.0170827,.0723974,.9105199),Il=new Oe().set(1.2249401,-.2249404,0,-.0420569,1.0420571,0,-.0196376,-.0786361,1.0982735),vs={[sn]:{transfer:Zs,primaries:Qs,toReference:i=>i,fromReference:i=>i},[bt]:{transfer:et,primaries:Qs,toReference:i=>i.convertSRGBToLinear(),fromReference:i=>i.convertLinearToSRGB()},[_r]:{transfer:Zs,primaries:er,toReference:i=>i.applyMatrix3(Il),fromReference:i=>i.applyMatrix3(Ll)},[co]:{transfer:et,primaries:er,toReference:i=>i.convertSRGBToLinear().applyMatrix3(Il),fromReference:i=>i.applyMatrix3(Ll).convertLinearToSRGB()}},Th=new Set([sn,_r]),je={enabled:!0,_workingColorSpace:sn,get workingColorSpace(){return this._workingColorSpace},set workingColorSpace(i){if(!Th.has(i))throw new Error(`Unsupported working color space, "${i}".`);this._workingColorSpace=i},convert:function(i,e,t){if(this.enabled===!1||e===t||!e||!t)return i;let n=vs[e].toReference,s=vs[t].fromReference;return s(n(i))},fromWorkingColorSpace:function(i,e){return this.convert(i,this._workingColorSpace,e)},toWorkingColorSpace:function(i,e){return this.convert(i,e,this._workingColorSpace)},getPrimaries:function(i){return vs[i].primaries},getTransfer:function(i){return i===jt?Zs:vs[i].transfer}};function Ii(i){return i<.04045?i*.0773993808:Math.pow(i*.9478672986+.0521327014,2.4)}function ea(i){return i<.0031308?i*12.92:1.055*Math.pow(i,.41666)-.055}var hi,sr=class{static getDataURL(e){if(/^data:/i.test(e.src)||typeof HTMLCanvasElement>"u")return e.src;let t;if(e instanceof HTMLCanvasElement)t=e;else{hi===void 0&&(hi=ir("canvas")),hi.width=e.width,hi.height=e.height;let n=hi.getContext("2d");e instanceof ImageData?n.putImageData(e,0,0):n.drawImage(e,0,0,e.width,e.height),t=hi}return t.width>2048||t.height>2048?(console.warn("THREE.ImageUtils.getDataURL: Image converted to jpg for performance reasons",e),t.toDataURL("image/jpeg",.6)):t.toDataURL("image/png")}static sRGBToLinear(e){if(typeof HTMLImageElement<"u"&&e instanceof HTMLImageElement||typeof HTMLCanvasElement<"u"&&e instanceof HTMLCanvasElement||typeof ImageBitmap<"u"&&e instanceof ImageBitmap){let t=ir("canvas");t.width=e.width,t.height=e.height;let n=t.getContext("2d");n.drawImage(e,0,0,e.width,e.height);let s=n.getImageData(0,0,e.width,e.height),r=s.data;for(let a=0;a<r.length;a++)r[a]=Ii(r[a]/255)*255;return n.putImageData(s,0,0),t}else if(e.data){let t=e.data.slice(0);for(let n=0;n<t.length;n++)t instanceof Uint8Array||t instanceof Uint8ClampedArray?t[n]=Math.floor(Ii(t[n]/255)*255):t[n]=Ii(t[n]);return{data:t,width:e.width,height:e.height}}else return console.warn("THREE.ImageUtils.sRGBToLinear(): Unsupported image type. No color space conversion applied."),e}},Rh=0,rr=class{constructor(e=null){this.isSource=!0,Object.defineProperty(this,"id",{value:Rh++}),this.uuid=zi(),this.data=e,this.version=0}set needsUpdate(e){e===!0&&this.version++}toJSON(e){let t=e===void 0||typeof e=="string";if(!t&&e.images[this.uuid]!==void 0)return e.images[this.uuid];let n={uuid:this.uuid,url:""},s=this.data;if(s!==null){let r;if(Array.isArray(s)){r=[];for(let a=0,o=s.length;a<o;a++)s[a].isDataTexture?r.push(ta(s[a].image)):r.push(ta(s[a]))}else r=ta(s);n.url=r}return t||(e.images[this.uuid]=n),n}};function ta(i){return typeof HTMLImageElement<"u"&&i instanceof HTMLImageElement||typeof HTMLCanvasElement<"u"&&i instanceof HTMLCanvasElement||typeof ImageBitmap<"u"&&i instanceof ImageBitmap?sr.getDataURL(i):i.data?{data:Array.from(i.data),width:i.width,height:i.height,type:i.data.constructor.name}:(console.warn("THREE.Texture: Unable to serialize Texture."),{})}var Bh=0,It=class i extends un{constructor(e=i.DEFAULT_IMAGE,t=i.DEFAULT_MAPPING,n=nn,s=nn,r=gt,a=Zn,o=yt,l=Kt,d=i.DEFAULT_ANISOTROPY,c=jt){super(),this.isTexture=!0,Object.defineProperty(this,"id",{value:Bh++}),this.uuid=zi(),this.name="",this.source=new rr(e),this.mipmaps=[],this.mapping=t,this.channel=0,this.wrapS=n,this.wrapT=s,this.magFilter=r,this.minFilter=a,this.anisotropy=d,this.format=o,this.internalFormat=null,this.type=l,this.offset=new we(0,0),this.repeat=new we(1,1),this.center=new we(0,0),this.rotation=0,this.matrixAutoUpdate=!0,this.matrix=new Oe,this.generateMipmaps=!0,this.premultiplyAlpha=!1,this.flipY=!0,this.unpackAlignment=4,typeof c=="string"?this.colorSpace=c:(es("THREE.Texture: Property .encoding has been replaced by .colorSpace."),this.colorSpace=c===Jn?bt:jt),this.userData={},this.version=0,this.onUpdate=null,this.isRenderTargetTexture=!1,this.needsPMREMUpdate=!1}get image(){return this.source.data}set image(e=null){this.source.data=e}updateMatrix(){this.matrix.setUvTransform(this.offset.x,this.offset.y,this.repeat.x,this.repeat.y,this.rotation,this.center.x,this.center.y)}clone(){return new this.constructor().copy(this)}copy(e){return this.name=e.name,this.source=e.source,this.mipmaps=e.mipmaps.slice(0),this.mapping=e.mapping,this.channel=e.channel,this.wrapS=e.wrapS,this.wrapT=e.wrapT,this.magFilter=e.magFilter,this.minFilter=e.minFilter,this.anisotropy=e.anisotropy,this.format=e.format,this.internalFormat=e.internalFormat,this.type=e.type,this.offset.copy(e.offset),this.repeat.copy(e.repeat),this.center.copy(e.center),this.rotation=e.rotation,this.matrixAutoUpdate=e.matrixAutoUpdate,this.matrix.copy(e.matrix),this.generateMipmaps=e.generateMipmaps,this.premultiplyAlpha=e.premultiplyAlpha,this.flipY=e.flipY,this.unpackAlignment=e.unpackAlignment,this.colorSpace=e.colorSpace,this.userData=JSON.parse(JSON.stringify(e.userData)),this.needsUpdate=!0,this}toJSON(e){let t=e===void 0||typeof e=="string";if(!t&&e.textures[this.uuid]!==void 0)return e.textures[this.uuid];let n={metadata:{version:4.6,type:"Texture",generator:"Texture.toJSON"},uuid:this.uuid,name:this.name,image:this.source.toJSON(e).uuid,mapping:this.mapping,channel:this.channel,repeat:[this.repeat.x,this.repeat.y],offset:[this.offset.x,this.offset.y],center:[this.center.x,this.center.y],rotation:this.rotation,wrap:[this.wrapS,this.wrapT],format:this.format,internalFormat:this.internalFormat,type:this.type,colorSpace:this.colorSpace,minFilter:this.minFilter,magFilter:this.magFilter,anisotropy:this.anisotropy,flipY:this.flipY,generateMipmaps:this.generateMipmaps,premultiplyAlpha:this.premultiplyAlpha,unpackAlignment:this.unpackAlignment};return Object.keys(this.userData).length>0&&(n.userData=this.userData),t||(e.textures[this.uuid]=n),n}dispose(){this.dispatchEvent({type:"dispose"})}transformUv(e){if(this.mapping!==vd)return e;if(e.applyMatrix3(this.matrix),e.x<0||e.x>1)switch(this.wrapS){case Ui:e.x=e.x-Math.floor(e.x);break;case nn:e.x=e.x<0?0:1;break;case wa:Math.abs(Math.floor(e.x)%2)===1?e.x=Math.ceil(e.x)-e.x:e.x=e.x-Math.floor(e.x);break}if(e.y<0||e.y>1)switch(this.wrapT){case Ui:e.y=e.y-Math.floor(e.y);break;case nn:e.y=e.y<0?0:1;break;case wa:Math.abs(Math.floor(e.y)%2)===1?e.y=Math.ceil(e.y)-e.y:e.y=e.y-Math.floor(e.y);break}return this.flipY&&(e.y=1-e.y),e}set needsUpdate(e){e===!0&&(this.version++,this.source.needsUpdate=!0)}get encoding(){return es("THREE.Texture: Property .encoding has been replaced by .colorSpace."),this.colorSpace===bt?Jn:Dd}set encoding(e){es("THREE.Texture: Property .encoding has been replaced by .colorSpace."),this.colorSpace=e===Jn?bt:jt}};It.DEFAULT_IMAGE=null;It.DEFAULT_MAPPING=vd;It.DEFAULT_ANISOTROPY=1;var St=class i{constructor(e=0,t=0,n=0,s=1){i.prototype.isVector4=!0,this.x=e,this.y=t,this.z=n,this.w=s}get width(){return this.z}set width(e){this.z=e}get height(){return this.w}set height(e){this.w=e}set(e,t,n,s){return this.x=e,this.y=t,this.z=n,this.w=s,this}setScalar(e){return this.x=e,this.y=e,this.z=e,this.w=e,this}setX(e){return this.x=e,this}setY(e){return this.y=e,this}setZ(e){return this.z=e,this}setW(e){return this.w=e,this}setComponent(e,t){switch(e){case 0:this.x=t;break;case 1:this.y=t;break;case 2:this.z=t;break;case 3:this.w=t;break;default:throw new Error("index is out of range: "+e)}return this}getComponent(e){switch(e){case 0:return this.x;case 1:return this.y;case 2:return this.z;case 3:return this.w;default:throw new Error("index is out of range: "+e)}}clone(){return new this.constructor(this.x,this.y,this.z,this.w)}copy(e){return this.x=e.x,this.y=e.y,this.z=e.z,this.w=e.w!==void 0?e.w:1,this}add(e){return this.x+=e.x,this.y+=e.y,this.z+=e.z,this.w+=e.w,this}addScalar(e){return this.x+=e,this.y+=e,this.z+=e,this.w+=e,this}addVectors(e,t){return this.x=e.x+t.x,this.y=e.y+t.y,this.z=e.z+t.z,this.w=e.w+t.w,this}addScaledVector(e,t){return this.x+=e.x*t,this.y+=e.y*t,this.z+=e.z*t,this.w+=e.w*t,this}sub(e){return this.x-=e.x,this.y-=e.y,this.z-=e.z,this.w-=e.w,this}subScalar(e){return this.x-=e,this.y-=e,this.z-=e,this.w-=e,this}subVectors(e,t){return this.x=e.x-t.x,this.y=e.y-t.y,this.z=e.z-t.z,this.w=e.w-t.w,this}multiply(e){return this.x*=e.x,this.y*=e.y,this.z*=e.z,this.w*=e.w,this}multiplyScalar(e){return this.x*=e,this.y*=e,this.z*=e,this.w*=e,this}applyMatrix4(e){let t=this.x,n=this.y,s=this.z,r=this.w,a=e.elements;return this.x=a[0]*t+a[4]*n+a[8]*s+a[12]*r,this.y=a[1]*t+a[5]*n+a[9]*s+a[13]*r,this.z=a[2]*t+a[6]*n+a[10]*s+a[14]*r,this.w=a[3]*t+a[7]*n+a[11]*s+a[15]*r,this}divideScalar(e){return this.multiplyScalar(1/e)}setAxisAngleFromQuaternion(e){this.w=2*Math.acos(e.w);let t=Math.sqrt(1-e.w*e.w);return t<1e-4?(this.x=1,this.y=0,this.z=0):(this.x=e.x/t,this.y=e.y/t,this.z=e.z/t),this}setAxisAngleFromRotationMatrix(e){let t,n,s,r,l=e.elements,d=l[0],c=l[4],h=l[8],u=l[1],p=l[5],x=l[9],g=l[2],m=l[6],f=l[10];if(Math.abs(c-u)<.01&&Math.abs(h-g)<.01&&Math.abs(x-m)<.01){if(Math.abs(c+u)<.1&&Math.abs(h+g)<.1&&Math.abs(x+m)<.1&&Math.abs(d+p+f-3)<.1)return this.set(1,0,0,0),this;t=Math.PI;let y=(d+1)/2,M=(p+1)/2,B=(f+1)/2,T=(c+u)/4,A=(h+g)/4,H=(x+m)/4;return y>M&&y>B?y<.01?(n=0,s=.707106781,r=.707106781):(n=Math.sqrt(y),s=T/n,r=A/n):M>B?M<.01?(n=.707106781,s=0,r=.707106781):(s=Math.sqrt(M),n=T/s,r=H/s):B<.01?(n=.707106781,s=.707106781,r=0):(r=Math.sqrt(B),n=A/r,s=H/r),this.set(n,s,r,t),this}let _=Math.sqrt((m-x)*(m-x)+(h-g)*(h-g)+(u-c)*(u-c));return Math.abs(_)<.001&&(_=1),this.x=(m-x)/_,this.y=(h-g)/_,this.z=(u-c)/_,this.w=Math.acos((d+p+f-1)/2),this}min(e){return this.x=Math.min(this.x,e.x),this.y=Math.min(this.y,e.y),this.z=Math.min(this.z,e.z),this.w=Math.min(this.w,e.w),this}max(e){return this.x=Math.max(this.x,e.x),this.y=Math.max(this.y,e.y),this.z=Math.max(this.z,e.z),this.w=Math.max(this.w,e.w),this}clamp(e,t){return this.x=Math.max(e.x,Math.min(t.x,this.x)),this.y=Math.max(e.y,Math.min(t.y,this.y)),this.z=Math.max(e.z,Math.min(t.z,this.z)),this.w=Math.max(e.w,Math.min(t.w,this.w)),this}clampScalar(e,t){return this.x=Math.max(e,Math.min(t,this.x)),this.y=Math.max(e,Math.min(t,this.y)),this.z=Math.max(e,Math.min(t,this.z)),this.w=Math.max(e,Math.min(t,this.w)),this}clampLength(e,t){let n=this.length();return this.divideScalar(n||1).multiplyScalar(Math.max(e,Math.min(t,n)))}floor(){return this.x=Math.floor(this.x),this.y=Math.floor(this.y),this.z=Math.floor(this.z),this.w=Math.floor(this.w),this}ceil(){return this.x=Math.ceil(this.x),this.y=Math.ceil(this.y),this.z=Math.ceil(this.z),this.w=Math.ceil(this.w),this}round(){return this.x=Math.round(this.x),this.y=Math.round(this.y),this.z=Math.round(this.z),this.w=Math.round(this.w),this}roundToZero(){return this.x=Math.trunc(this.x),this.y=Math.trunc(this.y),this.z=Math.trunc(this.z),this.w=Math.trunc(this.w),this}negate(){return this.x=-this.x,this.y=-this.y,this.z=-this.z,this.w=-this.w,this}dot(e){return this.x*e.x+this.y*e.y+this.z*e.z+this.w*e.w}lengthSq(){return this.x*this.x+this.y*this.y+this.z*this.z+this.w*this.w}length(){return Math.sqrt(this.x*this.x+this.y*this.y+this.z*this.z+this.w*this.w)}manhattanLength(){return Math.abs(this.x)+Math.abs(this.y)+Math.abs(this.z)+Math.abs(this.w)}normalize(){return this.divideScalar(this.length()||1)}setLength(e){return this.normalize().multiplyScalar(e)}lerp(e,t){return this.x+=(e.x-this.x)*t,this.y+=(e.y-this.y)*t,this.z+=(e.z-this.z)*t,this.w+=(e.w-this.w)*t,this}lerpVectors(e,t,n){return this.x=e.x+(t.x-e.x)*n,this.y=e.y+(t.y-e.y)*n,this.z=e.z+(t.z-e.z)*n,this.w=e.w+(t.w-e.w)*n,this}equals(e){return e.x===this.x&&e.y===this.y&&e.z===this.z&&e.w===this.w}fromArray(e,t=0){return this.x=e[t],this.y=e[t+1],this.z=e[t+2],this.w=e[t+3],this}toArray(e=[],t=0){return e[t]=this.x,e[t+1]=this.y,e[t+2]=this.z,e[t+3]=this.w,e}fromBufferAttribute(e,t){return this.x=e.getX(t),this.y=e.getY(t),this.z=e.getZ(t),this.w=e.getW(t),this}random(){return this.x=Math.random(),this.y=Math.random(),this.z=Math.random(),this.w=Math.random(),this}*[Symbol.iterator](){yield this.x,yield this.y,yield this.z,yield this.w}},Ba=class extends un{constructor(e=1,t=1,n={}){super(),this.isRenderTarget=!0,this.width=e,this.height=t,this.depth=1,this.scissor=new St(0,0,e,t),this.scissorTest=!1,this.viewport=new St(0,0,e,t);let s={width:e,height:t,depth:1};n.encoding!==void 0&&(es("THREE.WebGLRenderTarget: option.encoding has been replaced by option.colorSpace."),n.colorSpace=n.encoding===Jn?bt:jt),n=Object.assign({generateMipmaps:!1,internalFormat:null,minFilter:gt,depthBuffer:!0,stencilBuffer:!1,depthTexture:null,samples:0},n),this.texture=new It(s,n.mapping,n.wrapS,n.wrapT,n.magFilter,n.minFilter,n.format,n.type,n.anisotropy,n.colorSpace),this.texture.isRenderTargetTexture=!0,this.texture.flipY=!1,this.texture.generateMipmaps=n.generateMipmaps,this.texture.internalFormat=n.internalFormat,this.depthBuffer=n.depthBuffer,this.stencilBuffer=n.stencilBuffer,this.depthTexture=n.depthTexture,this.samples=n.samples}setSize(e,t,n=1){(this.width!==e||this.height!==t||this.depth!==n)&&(this.width=e,this.height=t,this.depth=n,this.texture.image.width=e,this.texture.image.height=t,this.texture.image.depth=n,this.dispose()),this.viewport.set(0,0,e,t),this.scissor.set(0,0,e,t)}clone(){return new this.constructor().copy(this)}copy(e){this.width=e.width,this.height=e.height,this.depth=e.depth,this.scissor.copy(e.scissor),this.scissorTest=e.scissorTest,this.viewport.copy(e.viewport),this.texture=e.texture.clone(),this.texture.isRenderTargetTexture=!0;let t=Object.assign({},e.texture.image);return this.texture.source=new rr(t),this.depthBuffer=e.depthBuffer,this.stencilBuffer=e.stencilBuffer,e.depthTexture!==null&&(this.depthTexture=e.depthTexture.clone()),this.samples=e.samples,this}dispose(){this.dispatchEvent({type:"dispose"})}},rn=class extends Ba{constructor(e=1,t=1,n={}){super(e,t,n),this.isWebGLRenderTarget=!0}},ar=class extends It{constructor(e=null,t=1,n=1,s=1){super(null),this.isDataArrayTexture=!0,this.image={data:e,width:t,height:n,depth:s},this.magFilter=lt,this.minFilter=lt,this.wrapR=nn,this.generateMipmaps=!1,this.flipY=!1,this.unpackAlignment=1}};var Da=class extends It{constructor(e=null,t=1,n=1,s=1){super(null),this.isData3DTexture=!0,this.image={data:e,width:t,height:n,depth:s},this.magFilter=lt,this.minFilter=lt,this.wrapR=nn,this.generateMipmaps=!1,this.flipY=!1,this.unpackAlignment=1}};var Mt=class{constructor(e=0,t=0,n=0,s=1){this.isQuaternion=!0,this._x=e,this._y=t,this._z=n,this._w=s}static slerpFlat(e,t,n,s,r,a,o){let l=n[s+0],d=n[s+1],c=n[s+2],h=n[s+3],u=r[a+0],p=r[a+1],x=r[a+2],g=r[a+3];if(o===0){e[t+0]=l,e[t+1]=d,e[t+2]=c,e[t+3]=h;return}if(o===1){e[t+0]=u,e[t+1]=p,e[t+2]=x,e[t+3]=g;return}if(h!==g||l!==u||d!==p||c!==x){let m=1-o,f=l*u+d*p+c*x+h*g,_=f>=0?1:-1,y=1-f*f;if(y>Number.EPSILON){let B=Math.sqrt(y),T=Math.atan2(B,f*_);m=Math.sin(m*T)/B,o=Math.sin(o*T)/B}let M=o*_;if(l=l*m+u*M,d=d*m+p*M,c=c*m+x*M,h=h*m+g*M,m===1-o){let B=1/Math.sqrt(l*l+d*d+c*c+h*h);l*=B,d*=B,c*=B,h*=B}}e[t]=l,e[t+1]=d,e[t+2]=c,e[t+3]=h}static multiplyQuaternionsFlat(e,t,n,s,r,a){let o=n[s],l=n[s+1],d=n[s+2],c=n[s+3],h=r[a],u=r[a+1],p=r[a+2],x=r[a+3];return e[t]=o*x+c*h+l*p-d*u,e[t+1]=l*x+c*u+d*h-o*p,e[t+2]=d*x+c*p+o*u-l*h,e[t+3]=c*x-o*h-l*u-d*p,e}get x(){return this._x}set x(e){this._x=e,this._onChangeCallback()}get y(){return this._y}set y(e){this._y=e,this._onChangeCallback()}get z(){return this._z}set z(e){this._z=e,this._onChangeCallback()}get w(){return this._w}set w(e){this._w=e,this._onChangeCallback()}set(e,t,n,s){return this._x=e,this._y=t,this._z=n,this._w=s,this._onChangeCallback(),this}clone(){return new this.constructor(this._x,this._y,this._z,this._w)}copy(e){return this._x=e.x,this._y=e.y,this._z=e.z,this._w=e.w,this._onChangeCallback(),this}setFromEuler(e,t=!0){let n=e._x,s=e._y,r=e._z,a=e._order,o=Math.cos,l=Math.sin,d=o(n/2),c=o(s/2),h=o(r/2),u=l(n/2),p=l(s/2),x=l(r/2);switch(a){case"XYZ":this._x=u*c*h+d*p*x,this._y=d*p*h-u*c*x,this._z=d*c*x+u*p*h,this._w=d*c*h-u*p*x;break;case"YXZ":this._x=u*c*h+d*p*x,this._y=d*p*h-u*c*x,this._z=d*c*x-u*p*h,this._w=d*c*h+u*p*x;break;case"ZXY":this._x=u*c*h-d*p*x,this._y=d*p*h+u*c*x,this._z=d*c*x+u*p*h,this._w=d*c*h-u*p*x;break;case"ZYX":this._x=u*c*h-d*p*x,this._y=d*p*h+u*c*x,this._z=d*c*x-u*p*h,this._w=d*c*h+u*p*x;break;case"YZX":this._x=u*c*h+d*p*x,this._y=d*p*h+u*c*x,this._z=d*c*x-u*p*h,this._w=d*c*h-u*p*x;break;case"XZY":this._x=u*c*h-d*p*x,this._y=d*p*h-u*c*x,this._z=d*c*x+u*p*h,this._w=d*c*h+u*p*x;break;default:console.warn("THREE.Quaternion: .setFromEuler() encountered an unknown order: "+a)}return t===!0&&this._onChangeCallback(),this}setFromAxisAngle(e,t){let n=t/2,s=Math.sin(n);return this._x=e.x*s,this._y=e.y*s,this._z=e.z*s,this._w=Math.cos(n),this._onChangeCallback(),this}setFromRotationMatrix(e){let t=e.elements,n=t[0],s=t[4],r=t[8],a=t[1],o=t[5],l=t[9],d=t[2],c=t[6],h=t[10],u=n+o+h;if(u>0){let p=.5/Math.sqrt(u+1);this._w=.25/p,this._x=(c-l)*p,this._y=(r-d)*p,this._z=(a-s)*p}else if(n>o&&n>h){let p=2*Math.sqrt(1+n-o-h);this._w=(c-l)/p,this._x=.25*p,this._y=(s+a)/p,this._z=(r+d)/p}else if(o>h){let p=2*Math.sqrt(1+o-n-h);this._w=(r-d)/p,this._x=(s+a)/p,this._y=.25*p,this._z=(l+c)/p}else{let p=2*Math.sqrt(1+h-n-o);this._w=(a-s)/p,this._x=(r+d)/p,this._y=(l+c)/p,this._z=.25*p}return this._onChangeCallback(),this}setFromUnitVectors(e,t){let n=e.dot(t)+1;return n<Number.EPSILON?(n=0,Math.abs(e.x)>Math.abs(e.z)?(this._x=-e.y,this._y=e.x,this._z=0,this._w=n):(this._x=0,this._y=-e.z,this._z=e.y,this._w=n)):(this._x=e.y*t.z-e.z*t.y,this._y=e.z*t.x-e.x*t.z,this._z=e.x*t.y-e.y*t.x,this._w=n),this.normalize()}angleTo(e){return 2*Math.acos(Math.abs(_t(this.dot(e),-1,1)))}rotateTowards(e,t){let n=this.angleTo(e);if(n===0)return this;let s=Math.min(1,t/n);return this.slerp(e,s),this}identity(){return this.set(0,0,0,1)}invert(){return this.conjugate()}conjugate(){return this._x*=-1,this._y*=-1,this._z*=-1,this._onChangeCallback(),this}dot(e){return this._x*e._x+this._y*e._y+this._z*e._z+this._w*e._w}lengthSq(){return this._x*this._x+this._y*this._y+this._z*this._z+this._w*this._w}length(){return Math.sqrt(this._x*this._x+this._y*this._y+this._z*this._z+this._w*this._w)}normalize(){let e=this.length();return e===0?(this._x=0,this._y=0,this._z=0,this._w=1):(e=1/e,this._x=this._x*e,this._y=this._y*e,this._z=this._z*e,this._w=this._w*e),this._onChangeCallback(),this}multiply(e){return this.multiplyQuaternions(this,e)}premultiply(e){return this.multiplyQuaternions(e,this)}multiplyQuaternions(e,t){let n=e._x,s=e._y,r=e._z,a=e._w,o=t._x,l=t._y,d=t._z,c=t._w;return this._x=n*c+a*o+s*d-r*l,this._y=s*c+a*l+r*o-n*d,this._z=r*c+a*d+n*l-s*o,this._w=a*c-n*o-s*l-r*d,this._onChangeCallback(),this}slerp(e,t){if(t===0)return this;if(t===1)return this.copy(e);let n=this._x,s=this._y,r=this._z,a=this._w,o=a*e._w+n*e._x+s*e._y+r*e._z;if(o<0?(this._w=-e._w,this._x=-e._x,this._y=-e._y,this._z=-e._z,o=-o):this.copy(e),o>=1)return this._w=a,this._x=n,this._y=s,this._z=r,this;let l=1-o*o;if(l<=Number.EPSILON){let p=1-t;return this._w=p*a+t*this._w,this._x=p*n+t*this._x,this._y=p*s+t*this._y,this._z=p*r+t*this._z,this.normalize(),this}let d=Math.sqrt(l),c=Math.atan2(d,o),h=Math.sin((1-t)*c)/d,u=Math.sin(t*c)/d;return this._w=a*h+this._w*u,this._x=n*h+this._x*u,this._y=s*h+this._y*u,this._z=r*h+this._z*u,this._onChangeCallback(),this}slerpQuaternions(e,t,n){return this.copy(e).slerp(t,n)}random(){let e=Math.random(),t=Math.sqrt(1-e),n=Math.sqrt(e),s=2*Math.PI*Math.random(),r=2*Math.PI*Math.random();return this.set(t*Math.cos(s),n*Math.sin(r),n*Math.cos(r),t*Math.sin(s))}equals(e){return e._x===this._x&&e._y===this._y&&e._z===this._z&&e._w===this._w}fromArray(e,t=0){return this._x=e[t],this._y=e[t+1],this._z=e[t+2],this._w=e[t+3],this._onChangeCallback(),this}toArray(e=[],t=0){return e[t]=this._x,e[t+1]=this._y,e[t+2]=this._z,e[t+3]=this._w,e}fromBufferAttribute(e,t){return this._x=e.getX(t),this._y=e.getY(t),this._z=e.getZ(t),this._w=e.getW(t),this._onChangeCallback(),this}toJSON(){return this.toArray()}_onChange(e){return this._onChangeCallback=e,this}_onChangeCallback(){}*[Symbol.iterator](){yield this._x,yield this._y,yield this._z,yield this._w}},L=class i{constructor(e=0,t=0,n=0){i.prototype.isVector3=!0,this.x=e,this.y=t,this.z=n}set(e,t,n){return n===void 0&&(n=this.z),this.x=e,this.y=t,this.z=n,this}setScalar(e){return this.x=e,this.y=e,this.z=e,this}setX(e){return this.x=e,this}setY(e){return this.y=e,this}setZ(e){return this.z=e,this}setComponent(e,t){switch(e){case 0:this.x=t;break;case 1:this.y=t;break;case 2:this.z=t;break;default:throw new Error("index is out of range: "+e)}return this}getComponent(e){switch(e){case 0:return this.x;case 1:return this.y;case 2:return this.z;default:throw new Error("index is out of range: "+e)}}clone(){return new this.constructor(this.x,this.y,this.z)}copy(e){return this.x=e.x,this.y=e.y,this.z=e.z,this}add(e){return this.x+=e.x,this.y+=e.y,this.z+=e.z,this}addScalar(e){return this.x+=e,this.y+=e,this.z+=e,this}addVectors(e,t){return this.x=e.x+t.x,this.y=e.y+t.y,this.z=e.z+t.z,this}addScaledVector(e,t){return this.x+=e.x*t,this.y+=e.y*t,this.z+=e.z*t,this}sub(e){return this.x-=e.x,this.y-=e.y,this.z-=e.z,this}subScalar(e){return this.x-=e,this.y-=e,this.z-=e,this}subVectors(e,t){return this.x=e.x-t.x,this.y=e.y-t.y,this.z=e.z-t.z,this}multiply(e){return this.x*=e.x,this.y*=e.y,this.z*=e.z,this}multiplyScalar(e){return this.x*=e,this.y*=e,this.z*=e,this}multiplyVectors(e,t){return this.x=e.x*t.x,this.y=e.y*t.y,this.z=e.z*t.z,this}applyEuler(e){return this.applyQuaternion(Pl.setFromEuler(e))}applyAxisAngle(e,t){return this.applyQuaternion(Pl.setFromAxisAngle(e,t))}applyMatrix3(e){let t=this.x,n=this.y,s=this.z,r=e.elements;return this.x=r[0]*t+r[3]*n+r[6]*s,this.y=r[1]*t+r[4]*n+r[7]*s,this.z=r[2]*t+r[5]*n+r[8]*s,this}applyNormalMatrix(e){return this.applyMatrix3(e).normalize()}applyMatrix4(e){let t=this.x,n=this.y,s=this.z,r=e.elements,a=1/(r[3]*t+r[7]*n+r[11]*s+r[15]);return this.x=(r[0]*t+r[4]*n+r[8]*s+r[12])*a,this.y=(r[1]*t+r[5]*n+r[9]*s+r[13])*a,this.z=(r[2]*t+r[6]*n+r[10]*s+r[14])*a,this}applyQuaternion(e){let t=this.x,n=this.y,s=this.z,r=e.x,a=e.y,o=e.z,l=e.w,d=2*(a*s-o*n),c=2*(o*t-r*s),h=2*(r*n-a*t);return this.x=t+l*d+a*h-o*c,this.y=n+l*c+o*d-r*h,this.z=s+l*h+r*c-a*d,this}project(e){return this.applyMatrix4(e.matrixWorldInverse).applyMatrix4(e.projectionMatrix)}unproject(e){return this.applyMatrix4(e.projectionMatrixInverse).applyMatrix4(e.matrixWorld)}transformDirection(e){let t=this.x,n=this.y,s=this.z,r=e.elements;return this.x=r[0]*t+r[4]*n+r[8]*s,this.y=r[1]*t+r[5]*n+r[9]*s,this.z=r[2]*t+r[6]*n+r[10]*s,this.normalize()}divide(e){return this.x/=e.x,this.y/=e.y,this.z/=e.z,this}divideScalar(e){return this.multiplyScalar(1/e)}min(e){return this.x=Math.min(this.x,e.x),this.y=Math.min(this.y,e.y),this.z=Math.min(this.z,e.z),this}max(e){return this.x=Math.max(this.x,e.x),this.y=Math.max(this.y,e.y),this.z=Math.max(this.z,e.z),this}clamp(e,t){return this.x=Math.max(e.x,Math.min(t.x,this.x)),this.y=Math.max(e.y,Math.min(t.y,this.y)),this.z=Math.max(e.z,Math.min(t.z,this.z)),this}clampScalar(e,t){return this.x=Math.max(e,Math.min(t,this.x)),this.y=Math.max(e,Math.min(t,this.y)),this.z=Math.max(e,Math.min(t,this.z)),this}clampLength(e,t){let n=this.length();return this.divideScalar(n||1).multiplyScalar(Math.max(e,Math.min(t,n)))}floor(){return this.x=Math.floor(this.x),this.y=Math.floor(this.y),this.z=Math.floor(this.z),this}ceil(){return this.x=Math.ceil(this.x),this.y=Math.ceil(this.y),this.z=Math.ceil(this.z),this}round(){return this.x=Math.round(this.x),this.y=Math.round(this.y),this.z=Math.round(this.z),this}roundToZero(){return this.x=Math.trunc(this.x),this.y=Math.trunc(this.y),this.z=Math.trunc(this.z),this}negate(){return this.x=-this.x,this.y=-this.y,this.z=-this.z,this}dot(e){return this.x*e.x+this.y*e.y+this.z*e.z}lengthSq(){return this.x*this.x+this.y*this.y+this.z*this.z}length(){return Math.sqrt(this.x*this.x+this.y*this.y+this.z*this.z)}manhattanLength(){return Math.abs(this.x)+Math.abs(this.y)+Math.abs(this.z)}normalize(){return this.divideScalar(this.length()||1)}setLength(e){return this.normalize().multiplyScalar(e)}lerp(e,t){return this.x+=(e.x-this.x)*t,this.y+=(e.y-this.y)*t,this.z+=(e.z-this.z)*t,this}lerpVectors(e,t,n){return this.x=e.x+(t.x-e.x)*n,this.y=e.y+(t.y-e.y)*n,this.z=e.z+(t.z-e.z)*n,this}cross(e){return this.crossVectors(this,e)}crossVectors(e,t){let n=e.x,s=e.y,r=e.z,a=t.x,o=t.y,l=t.z;return this.x=s*l-r*o,this.y=r*a-n*l,this.z=n*o-s*a,this}projectOnVector(e){let t=e.lengthSq();if(t===0)return this.set(0,0,0);let n=e.dot(this)/t;return this.copy(e).multiplyScalar(n)}projectOnPlane(e){return na.copy(this).projectOnVector(e),this.sub(na)}reflect(e){return this.sub(na.copy(e).multiplyScalar(2*this.dot(e)))}angleTo(e){let t=Math.sqrt(this.lengthSq()*e.lengthSq());if(t===0)return Math.PI/2;let n=this.dot(e)/t;return Math.acos(_t(n,-1,1))}distanceTo(e){return Math.sqrt(this.distanceToSquared(e))}distanceToSquared(e){let t=this.x-e.x,n=this.y-e.y,s=this.z-e.z;return t*t+n*n+s*s}manhattanDistanceTo(e){return Math.abs(this.x-e.x)+Math.abs(this.y-e.y)+Math.abs(this.z-e.z)}setFromSpherical(e){return this.setFromSphericalCoords(e.radius,e.phi,e.theta)}setFromSphericalCoords(e,t,n){let s=Math.sin(t)*e;return this.x=s*Math.sin(n),this.y=Math.cos(t)*e,this.z=s*Math.cos(n),this}setFromCylindrical(e){return this.setFromCylindricalCoords(e.radius,e.theta,e.y)}setFromCylindricalCoords(e,t,n){return this.x=e*Math.sin(t),this.y=n,this.z=e*Math.cos(t),this}setFromMatrixPosition(e){let t=e.elements;return this.x=t[12],this.y=t[13],this.z=t[14],this}setFromMatrixScale(e){let t=this.setFromMatrixColumn(e,0).length(),n=this.setFromMatrixColumn(e,1).length(),s=this.setFromMatrixColumn(e,2).length();return this.x=t,this.y=n,this.z=s,this}setFromMatrixColumn(e,t){return this.fromArray(e.elements,t*4)}setFromMatrix3Column(e,t){return this.fromArray(e.elements,t*3)}setFromEuler(e){return this.x=e._x,this.y=e._y,this.z=e._z,this}setFromColor(e){return this.x=e.r,this.y=e.g,this.z=e.b,this}equals(e){return e.x===this.x&&e.y===this.y&&e.z===this.z}fromArray(e,t=0){return this.x=e[t],this.y=e[t+1],this.z=e[t+2],this}toArray(e=[],t=0){return e[t]=this.x,e[t+1]=this.y,e[t+2]=this.z,e}fromBufferAttribute(e,t){return this.x=e.getX(t),this.y=e.getY(t),this.z=e.getZ(t),this}random(){return this.x=Math.random(),this.y=Math.random(),this.z=Math.random(),this}randomDirection(){let e=(Math.random()-.5)*2,t=Math.random()*Math.PI*2,n=Math.sqrt(1-e**2);return this.x=n*Math.cos(t),this.y=n*Math.sin(t),this.z=e,this}*[Symbol.iterator](){yield this.x,yield this.y,yield this.z}},na=new L,Pl=new Mt,vn=class{constructor(e=new L(1/0,1/0,1/0),t=new L(-1/0,-1/0,-1/0)){this.isBox3=!0,this.min=e,this.max=t}set(e,t){return this.min.copy(e),this.max.copy(t),this}setFromArray(e){this.makeEmpty();for(let t=0,n=e.length;t<n;t+=3)this.expandByPoint(Zt.fromArray(e,t));return this}setFromBufferAttribute(e){this.makeEmpty();for(let t=0,n=e.count;t<n;t++)this.expandByPoint(Zt.fromBufferAttribute(e,t));return this}setFromPoints(e){this.makeEmpty();for(let t=0,n=e.length;t<n;t++)this.expandByPoint(e[t]);return this}setFromCenterAndSize(e,t){let n=Zt.copy(t).multiplyScalar(.5);return this.min.copy(e).sub(n),this.max.copy(e).add(n),this}setFromObject(e,t=!1){return this.makeEmpty(),this.expandByObject(e,t)}clone(){return new this.constructor().copy(this)}copy(e){return this.min.copy(e.min),this.max.copy(e.max),this}makeEmpty(){return this.min.x=this.min.y=this.min.z=1/0,this.max.x=this.max.y=this.max.z=-1/0,this}isEmpty(){return this.max.x<this.min.x||this.max.y<this.min.y||this.max.z<this.min.z}getCenter(e){return this.isEmpty()?e.set(0,0,0):e.addVectors(this.min,this.max).multiplyScalar(.5)}getSize(e){return this.isEmpty()?e.set(0,0,0):e.subVectors(this.max,this.min)}expandByPoint(e){return this.min.min(e),this.max.max(e),this}expandByVector(e){return this.min.sub(e),this.max.add(e),this}expandByScalar(e){return this.min.addScalar(-e),this.max.addScalar(e),this}expandByObject(e,t=!1){e.updateWorldMatrix(!1,!1);let n=e.geometry;if(n!==void 0){let r=n.getAttribute("position");if(t===!0&&r!==void 0&&e.isInstancedMesh!==!0)for(let a=0,o=r.count;a<o;a++)e.isMesh===!0?e.getVertexPosition(a,Zt):Zt.fromBufferAttribute(r,a),Zt.applyMatrix4(e.matrixWorld),this.expandByPoint(Zt);else e.boundingBox!==void 0?(e.boundingBox===null&&e.computeBoundingBox(),_s.copy(e.boundingBox)):(n.boundingBox===null&&n.computeBoundingBox(),_s.copy(n.boundingBox)),_s.applyMatrix4(e.matrixWorld),this.union(_s)}let s=e.children;for(let r=0,a=s.length;r<a;r++)this.expandByObject(s[r],t);return this}containsPoint(e){return!(e.x<this.min.x||e.x>this.max.x||e.y<this.min.y||e.y>this.max.y||e.z<this.min.z||e.z>this.max.z)}containsBox(e){return this.min.x<=e.min.x&&e.max.x<=this.max.x&&this.min.y<=e.min.y&&e.max.y<=this.max.y&&this.min.z<=e.min.z&&e.max.z<=this.max.z}getParameter(e,t){return t.set((e.x-this.min.x)/(this.max.x-this.min.x),(e.y-this.min.y)/(this.max.y-this.min.y),(e.z-this.min.z)/(this.max.z-this.min.z))}intersectsBox(e){return!(e.max.x<this.min.x||e.min.x>this.max.x||e.max.y<this.min.y||e.min.y>this.max.y||e.max.z<this.min.z||e.min.z>this.max.z)}intersectsSphere(e){return this.clampPoint(e.center,Zt),Zt.distanceToSquared(e.center)<=e.radius*e.radius}intersectsPlane(e){let t,n;return e.normal.x>0?(t=e.normal.x*this.min.x,n=e.normal.x*this.max.x):(t=e.normal.x*this.max.x,n=e.normal.x*this.min.x),e.normal.y>0?(t+=e.normal.y*this.min.y,n+=e.normal.y*this.max.y):(t+=e.normal.y*this.max.y,n+=e.normal.y*this.min.y),e.normal.z>0?(t+=e.normal.z*this.min.z,n+=e.normal.z*this.max.z):(t+=e.normal.z*this.max.z,n+=e.normal.z*this.min.z),t<=-e.constant&&n>=-e.constant}intersectsTriangle(e){if(this.isEmpty())return!1;this.getCenter(Xi),Ms.subVectors(this.max,Xi),pi.subVectors(e.a,Xi),fi.subVectors(e.b,Xi),mi.subVectors(e.c,Xi),An.subVectors(fi,pi),wn.subVectors(mi,fi),zn.subVectors(pi,mi);let t=[0,-An.z,An.y,0,-wn.z,wn.y,0,-zn.z,zn.y,An.z,0,-An.x,wn.z,0,-wn.x,zn.z,0,-zn.x,-An.y,An.x,0,-wn.y,wn.x,0,-zn.y,zn.x,0];return!ia(t,pi,fi,mi,Ms)||(t=[1,0,0,0,1,0,0,0,1],!ia(t,pi,fi,mi,Ms))?!1:(As.crossVectors(An,wn),t=[As.x,As.y,As.z],ia(t,pi,fi,mi,Ms))}clampPoint(e,t){return t.copy(e).clamp(this.min,this.max)}distanceToPoint(e){return this.clampPoint(e,Zt).distanceTo(e)}getBoundingSphere(e){return this.isEmpty()?e.makeEmpty():(this.getCenter(e.center),e.radius=this.getSize(Zt).length()*.5),e}intersect(e){return this.min.max(e.min),this.max.min(e.max),this.isEmpty()&&this.makeEmpty(),this}union(e){return this.min.min(e.min),this.max.max(e.max),this}applyMatrix4(e){return this.isEmpty()?this:(xn[0].set(this.min.x,this.min.y,this.min.z).applyMatrix4(e),xn[1].set(this.min.x,this.min.y,this.max.z).applyMatrix4(e),xn[2].set(this.min.x,this.max.y,this.min.z).applyMatrix4(e),xn[3].set(this.min.x,this.max.y,this.max.z).applyMatrix4(e),xn[4].set(this.max.x,this.min.y,this.min.z).applyMatrix4(e),xn[5].set(this.max.x,this.min.y,this.max.z).applyMatrix4(e),xn[6].set(this.max.x,this.max.y,this.min.z).applyMatrix4(e),xn[7].set(this.max.x,this.max.y,this.max.z).applyMatrix4(e),this.setFromPoints(xn),this)}translate(e){return this.min.add(e),this.max.add(e),this}equals(e){return e.min.equals(this.min)&&e.max.equals(this.max)}},xn=[new L,new L,new L,new L,new L,new L,new L,new L],Zt=new L,_s=new vn,pi=new L,fi=new L,mi=new L,An=new L,wn=new L,zn=new L,Xi=new L,Ms=new L,As=new L,Vn=new L;function ia(i,e,t,n,s){for(let r=0,a=i.length-3;r<=a;r+=3){Vn.fromArray(i,r);let o=s.x*Math.abs(Vn.x)+s.y*Math.abs(Vn.y)+s.z*Math.abs(Vn.z),l=e.dot(Vn),d=t.dot(Vn),c=n.dot(Vn);if(Math.max(-Math.max(l,d,c),Math.min(l,d,c))>o)return!1}return!0}var Dh=new vn,Yi=new L,sa=new L,_n=class{constructor(e=new L,t=-1){this.isSphere=!0,this.center=e,this.radius=t}set(e,t){return this.center.copy(e),this.radius=t,this}setFromPoints(e,t){let n=this.center;t!==void 0?n.copy(t):Dh.setFromPoints(e).getCenter(n);let s=0;for(let r=0,a=e.length;r<a;r++)s=Math.max(s,n.distanceToSquared(e[r]));return this.radius=Math.sqrt(s),this}copy(e){return this.center.copy(e.center),this.radius=e.radius,this}isEmpty(){return this.radius<0}makeEmpty(){return this.center.set(0,0,0),this.radius=-1,this}containsPoint(e){return e.distanceToSquared(this.center)<=this.radius*this.radius}distanceToPoint(e){return e.distanceTo(this.center)-this.radius}intersectsSphere(e){let t=this.radius+e.radius;return e.center.distanceToSquared(this.center)<=t*t}intersectsBox(e){return e.intersectsSphere(this)}intersectsPlane(e){return Math.abs(e.distanceToPoint(this.center))<=this.radius}clampPoint(e,t){let n=this.center.distanceToSquared(e);return t.copy(e),n>this.radius*this.radius&&(t.sub(this.center).normalize(),t.multiplyScalar(this.radius).add(this.center)),t}getBoundingBox(e){return this.isEmpty()?(e.makeEmpty(),e):(e.set(this.center,this.center),e.expandByScalar(this.radius),e)}applyMatrix4(e){return this.center.applyMatrix4(e),this.radius=this.radius*e.getMaxScaleOnAxis(),this}translate(e){return this.center.add(e),this}expandByPoint(e){if(this.isEmpty())return this.center.copy(e),this.radius=0,this;Yi.subVectors(e,this.center);let t=Yi.lengthSq();if(t>this.radius*this.radius){let n=Math.sqrt(t),s=(n-this.radius)*.5;this.center.addScaledVector(Yi,s/n),this.radius+=s}return this}union(e){return e.isEmpty()?this:this.isEmpty()?(this.copy(e),this):(this.center.equals(e.center)===!0?this.radius=Math.max(this.radius,e.radius):(sa.subVectors(e.center,this.center).setLength(e.radius),this.expandByPoint(Yi.copy(e.center).add(sa)),this.expandByPoint(Yi.copy(e.center).sub(sa))),this)}equals(e){return e.center.equals(this.center)&&e.radius===this.radius}clone(){return new this.constructor().copy(this)}},gn=new L,ra=new L,ws=new L,Tn=new L,aa=new L,Ts=new L,oa=new L,Qn=class{constructor(e=new L,t=new L(0,0,-1)){this.origin=e,this.direction=t}set(e,t){return this.origin.copy(e),this.direction.copy(t),this}copy(e){return this.origin.copy(e.origin),this.direction.copy(e.direction),this}at(e,t){return t.copy(this.origin).addScaledVector(this.direction,e)}lookAt(e){return this.direction.copy(e).sub(this.origin).normalize(),this}recast(e){return this.origin.copy(this.at(e,gn)),this}closestPointToPoint(e,t){t.subVectors(e,this.origin);let n=t.dot(this.direction);return n<0?t.copy(this.origin):t.copy(this.origin).addScaledVector(this.direction,n)}distanceToPoint(e){return Math.sqrt(this.distanceSqToPoint(e))}distanceSqToPoint(e){let t=gn.subVectors(e,this.origin).dot(this.direction);return t<0?this.origin.distanceToSquared(e):(gn.copy(this.origin).addScaledVector(this.direction,t),gn.distanceToSquared(e))}distanceSqToSegment(e,t,n,s){ra.copy(e).add(t).multiplyScalar(.5),ws.copy(t).sub(e).normalize(),Tn.copy(this.origin).sub(ra);let r=e.distanceTo(t)*.5,a=-this.direction.dot(ws),o=Tn.dot(this.direction),l=-Tn.dot(ws),d=Tn.lengthSq(),c=Math.abs(1-a*a),h,u,p,x;if(c>0)if(h=a*l-o,u=a*o-l,x=r*c,h>=0)if(u>=-x)if(u<=x){let g=1/c;h*=g,u*=g,p=h*(h+a*u+2*o)+u*(a*h+u+2*l)+d}else u=r,h=Math.max(0,-(a*u+o)),p=-h*h+u*(u+2*l)+d;else u=-r,h=Math.max(0,-(a*u+o)),p=-h*h+u*(u+2*l)+d;else u<=-x?(h=Math.max(0,-(-a*r+o)),u=h>0?-r:Math.min(Math.max(-r,-l),r),p=-h*h+u*(u+2*l)+d):u<=x?(h=0,u=Math.min(Math.max(-r,-l),r),p=u*(u+2*l)+d):(h=Math.max(0,-(a*r+o)),u=h>0?r:Math.min(Math.max(-r,-l),r),p=-h*h+u*(u+2*l)+d);else u=a>0?-r:r,h=Math.max(0,-(a*u+o)),p=-h*h+u*(u+2*l)+d;return n&&n.copy(this.origin).addScaledVector(this.direction,h),s&&s.copy(ra).addScaledVector(ws,u),p}intersectSphere(e,t){gn.subVectors(e.center,this.origin);let n=gn.dot(this.direction),s=gn.dot(gn)-n*n,r=e.radius*e.radius;if(s>r)return null;let a=Math.sqrt(r-s),o=n-a,l=n+a;return l<0?null:o<0?this.at(l,t):this.at(o,t)}intersectsSphere(e){return this.distanceSqToPoint(e.center)<=e.radius*e.radius}distanceToPlane(e){let t=e.normal.dot(this.direction);if(t===0)return e.distanceToPoint(this.origin)===0?0:null;let n=-(this.origin.dot(e.normal)+e.constant)/t;return n>=0?n:null}intersectPlane(e,t){let n=this.distanceToPlane(e);return n===null?null:this.at(n,t)}intersectsPlane(e){let t=e.distanceToPoint(this.origin);return t===0||e.normal.dot(this.direction)*t<0}intersectBox(e,t){let n,s,r,a,o,l,d=1/this.direction.x,c=1/this.direction.y,h=1/this.direction.z,u=this.origin;return d>=0?(n=(e.min.x-u.x)*d,s=(e.max.x-u.x)*d):(n=(e.max.x-u.x)*d,s=(e.min.x-u.x)*d),c>=0?(r=(e.min.y-u.y)*c,a=(e.max.y-u.y)*c):(r=(e.max.y-u.y)*c,a=(e.min.y-u.y)*c),n>a||r>s||((r>n||isNaN(n))&&(n=r),(a<s||isNaN(s))&&(s=a),h>=0?(o=(e.min.z-u.z)*h,l=(e.max.z-u.z)*h):(o=(e.max.z-u.z)*h,l=(e.min.z-u.z)*h),n>l||o>s)||((o>n||n!==n)&&(n=o),(l<s||s!==s)&&(s=l),s<0)?null:this.at(n>=0?n:s,t)}intersectsBox(e){return this.intersectBox(e,gn)!==null}intersectTriangle(e,t,n,s,r){aa.subVectors(t,e),Ts.subVectors(n,e),oa.crossVectors(aa,Ts);let a=this.direction.dot(oa),o;if(a>0){if(s)return null;o=1}else if(a<0)o=-1,a=-a;else return null;Tn.subVectors(this.origin,e);let l=o*this.direction.dot(Ts.crossVectors(Tn,Ts));if(l<0)return null;let d=o*this.direction.dot(aa.cross(Tn));if(d<0||l+d>a)return null;let c=-o*Tn.dot(oa);return c<0?null:this.at(c/a,r)}applyMatrix4(e){return this.origin.applyMatrix4(e),this.direction.transformDirection(e),this}equals(e){return e.origin.equals(this.origin)&&e.direction.equals(this.direction)}clone(){return new this.constructor().copy(this)}},Ke=class i{constructor(e,t,n,s,r,a,o,l,d,c,h,u,p,x,g,m){i.prototype.isMatrix4=!0,this.elements=[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1],e!==void 0&&this.set(e,t,n,s,r,a,o,l,d,c,h,u,p,x,g,m)}set(e,t,n,s,r,a,o,l,d,c,h,u,p,x,g,m){let f=this.elements;return f[0]=e,f[4]=t,f[8]=n,f[12]=s,f[1]=r,f[5]=a,f[9]=o,f[13]=l,f[2]=d,f[6]=c,f[10]=h,f[14]=u,f[3]=p,f[7]=x,f[11]=g,f[15]=m,this}identity(){return this.set(1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1),this}clone(){return new i().fromArray(this.elements)}copy(e){let t=this.elements,n=e.elements;return t[0]=n[0],t[1]=n[1],t[2]=n[2],t[3]=n[3],t[4]=n[4],t[5]=n[5],t[6]=n[6],t[7]=n[7],t[8]=n[8],t[9]=n[9],t[10]=n[10],t[11]=n[11],t[12]=n[12],t[13]=n[13],t[14]=n[14],t[15]=n[15],this}copyPosition(e){let t=this.elements,n=e.elements;return t[12]=n[12],t[13]=n[13],t[14]=n[14],this}setFromMatrix3(e){let t=e.elements;return this.set(t[0],t[3],t[6],0,t[1],t[4],t[7],0,t[2],t[5],t[8],0,0,0,0,1),this}extractBasis(e,t,n){return e.setFromMatrixColumn(this,0),t.setFromMatrixColumn(this,1),n.setFromMatrixColumn(this,2),this}makeBasis(e,t,n){return this.set(e.x,t.x,n.x,0,e.y,t.y,n.y,0,e.z,t.z,n.z,0,0,0,0,1),this}extractRotation(e){let t=this.elements,n=e.elements,s=1/xi.setFromMatrixColumn(e,0).length(),r=1/xi.setFromMatrixColumn(e,1).length(),a=1/xi.setFromMatrixColumn(e,2).length();return t[0]=n[0]*s,t[1]=n[1]*s,t[2]=n[2]*s,t[3]=0,t[4]=n[4]*r,t[5]=n[5]*r,t[6]=n[6]*r,t[7]=0,t[8]=n[8]*a,t[9]=n[9]*a,t[10]=n[10]*a,t[11]=0,t[12]=0,t[13]=0,t[14]=0,t[15]=1,this}makeRotationFromEuler(e){let t=this.elements,n=e.x,s=e.y,r=e.z,a=Math.cos(n),o=Math.sin(n),l=Math.cos(s),d=Math.sin(s),c=Math.cos(r),h=Math.sin(r);if(e.order==="XYZ"){let u=a*c,p=a*h,x=o*c,g=o*h;t[0]=l*c,t[4]=-l*h,t[8]=d,t[1]=p+x*d,t[5]=u-g*d,t[9]=-o*l,t[2]=g-u*d,t[6]=x+p*d,t[10]=a*l}else if(e.order==="YXZ"){let u=l*c,p=l*h,x=d*c,g=d*h;t[0]=u+g*o,t[4]=x*o-p,t[8]=a*d,t[1]=a*h,t[5]=a*c,t[9]=-o,t[2]=p*o-x,t[6]=g+u*o,t[10]=a*l}else if(e.order==="ZXY"){let u=l*c,p=l*h,x=d*c,g=d*h;t[0]=u-g*o,t[4]=-a*h,t[8]=x+p*o,t[1]=p+x*o,t[5]=a*c,t[9]=g-u*o,t[2]=-a*d,t[6]=o,t[10]=a*l}else if(e.order==="ZYX"){let u=a*c,p=a*h,x=o*c,g=o*h;t[0]=l*c,t[4]=x*d-p,t[8]=u*d+g,t[1]=l*h,t[5]=g*d+u,t[9]=p*d-x,t[2]=-d,t[6]=o*l,t[10]=a*l}else if(e.order==="YZX"){let u=a*l,p=a*d,x=o*l,g=o*d;t[0]=l*c,t[4]=g-u*h,t[8]=x*h+p,t[1]=h,t[5]=a*c,t[9]=-o*c,t[2]=-d*c,t[6]=p*h+x,t[10]=u-g*h}else if(e.order==="XZY"){let u=a*l,p=a*d,x=o*l,g=o*d;t[0]=l*c,t[4]=-h,t[8]=d*c,t[1]=u*h+g,t[5]=a*c,t[9]=p*h-x,t[2]=x*h-p,t[6]=o*c,t[10]=g*h+u}return t[3]=0,t[7]=0,t[11]=0,t[12]=0,t[13]=0,t[14]=0,t[15]=1,this}makeRotationFromQuaternion(e){return this.compose(Lh,e,Ih)}lookAt(e,t,n){let s=this.elements;return Vt.subVectors(e,t),Vt.lengthSq()===0&&(Vt.z=1),Vt.normalize(),Rn.crossVectors(n,Vt),Rn.lengthSq()===0&&(Math.abs(n.z)===1?Vt.x+=1e-4:Vt.z+=1e-4,Vt.normalize(),Rn.crossVectors(n,Vt)),Rn.normalize(),Rs.crossVectors(Vt,Rn),s[0]=Rn.x,s[4]=Rs.x,s[8]=Vt.x,s[1]=Rn.y,s[5]=Rs.y,s[9]=Vt.y,s[2]=Rn.z,s[6]=Rs.z,s[10]=Vt.z,this}multiply(e){return this.multiplyMatrices(this,e)}premultiply(e){return this.multiplyMatrices(e,this)}multiplyMatrices(e,t){let n=e.elements,s=t.elements,r=this.elements,a=n[0],o=n[4],l=n[8],d=n[12],c=n[1],h=n[5],u=n[9],p=n[13],x=n[2],g=n[6],m=n[10],f=n[14],_=n[3],y=n[7],M=n[11],B=n[15],T=s[0],A=s[4],H=s[8],b=s[12],v=s[1],k=s[5],W=s[9],ie=s[13],D=s[2],P=s[6],V=s[10],Y=s[14],X=s[3],q=s[7],Z=s[11],te=s[15];return r[0]=a*T+o*v+l*D+d*X,r[4]=a*A+o*k+l*P+d*q,r[8]=a*H+o*W+l*V+d*Z,r[12]=a*b+o*ie+l*Y+d*te,r[1]=c*T+h*v+u*D+p*X,r[5]=c*A+h*k+u*P+p*q,r[9]=c*H+h*W+u*V+p*Z,r[13]=c*b+h*ie+u*Y+p*te,r[2]=x*T+g*v+m*D+f*X,r[6]=x*A+g*k+m*P+f*q,r[10]=x*H+g*W+m*V+f*Z,r[14]=x*b+g*ie+m*Y+f*te,r[3]=_*T+y*v+M*D+B*X,r[7]=_*A+y*k+M*P+B*q,r[11]=_*H+y*W+M*V+B*Z,r[15]=_*b+y*ie+M*Y+B*te,this}multiplyScalar(e){let t=this.elements;return t[0]*=e,t[4]*=e,t[8]*=e,t[12]*=e,t[1]*=e,t[5]*=e,t[9]*=e,t[13]*=e,t[2]*=e,t[6]*=e,t[10]*=e,t[14]*=e,t[3]*=e,t[7]*=e,t[11]*=e,t[15]*=e,this}determinant(){let e=this.elements,t=e[0],n=e[4],s=e[8],r=e[12],a=e[1],o=e[5],l=e[9],d=e[13],c=e[2],h=e[6],u=e[10],p=e[14],x=e[3],g=e[7],m=e[11],f=e[15];return x*(+r*l*h-s*d*h-r*o*u+n*d*u+s*o*p-n*l*p)+g*(+t*l*p-t*d*u+r*a*u-s*a*p+s*d*c-r*l*c)+m*(+t*d*h-t*o*p-r*a*h+n*a*p+r*o*c-n*d*c)+f*(-s*o*c-t*l*h+t*o*u+s*a*h-n*a*u+n*l*c)}transpose(){let e=this.elements,t;return t=e[1],e[1]=e[4],e[4]=t,t=e[2],e[2]=e[8],e[8]=t,t=e[6],e[6]=e[9],e[9]=t,t=e[3],e[3]=e[12],e[12]=t,t=e[7],e[7]=e[13],e[13]=t,t=e[11],e[11]=e[14],e[14]=t,this}setPosition(e,t,n){let s=this.elements;return e.isVector3?(s[12]=e.x,s[13]=e.y,s[14]=e.z):(s[12]=e,s[13]=t,s[14]=n),this}invert(){let e=this.elements,t=e[0],n=e[1],s=e[2],r=e[3],a=e[4],o=e[5],l=e[6],d=e[7],c=e[8],h=e[9],u=e[10],p=e[11],x=e[12],g=e[13],m=e[14],f=e[15],_=h*m*d-g*u*d+g*l*p-o*m*p-h*l*f+o*u*f,y=x*u*d-c*m*d-x*l*p+a*m*p+c*l*f-a*u*f,M=c*g*d-x*h*d+x*o*p-a*g*p-c*o*f+a*h*f,B=x*h*l-c*g*l-x*o*u+a*g*u+c*o*m-a*h*m,T=t*_+n*y+s*M+r*B;if(T===0)return this.set(0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0);let A=1/T;return e[0]=_*A,e[1]=(g*u*r-h*m*r-g*s*p+n*m*p+h*s*f-n*u*f)*A,e[2]=(o*m*r-g*l*r+g*s*d-n*m*d-o*s*f+n*l*f)*A,e[3]=(h*l*r-o*u*r-h*s*d+n*u*d+o*s*p-n*l*p)*A,e[4]=y*A,e[5]=(c*m*r-x*u*r+x*s*p-t*m*p-c*s*f+t*u*f)*A,e[6]=(x*l*r-a*m*r-x*s*d+t*m*d+a*s*f-t*l*f)*A,e[7]=(a*u*r-c*l*r+c*s*d-t*u*d-a*s*p+t*l*p)*A,e[8]=M*A,e[9]=(x*h*r-c*g*r-x*n*p+t*g*p+c*n*f-t*h*f)*A,e[10]=(a*g*r-x*o*r+x*n*d-t*g*d-a*n*f+t*o*f)*A,e[11]=(c*o*r-a*h*r-c*n*d+t*h*d+a*n*p-t*o*p)*A,e[12]=B*A,e[13]=(c*g*s-x*h*s+x*n*u-t*g*u-c*n*m+t*h*m)*A,e[14]=(x*o*s-a*g*s-x*n*l+t*g*l+a*n*m-t*o*m)*A,e[15]=(a*h*s-c*o*s+c*n*l-t*h*l-a*n*u+t*o*u)*A,this}scale(e){let t=this.elements,n=e.x,s=e.y,r=e.z;return t[0]*=n,t[4]*=s,t[8]*=r,t[1]*=n,t[5]*=s,t[9]*=r,t[2]*=n,t[6]*=s,t[10]*=r,t[3]*=n,t[7]*=s,t[11]*=r,this}getMaxScaleOnAxis(){let e=this.elements,t=e[0]*e[0]+e[1]*e[1]+e[2]*e[2],n=e[4]*e[4]+e[5]*e[5]+e[6]*e[6],s=e[8]*e[8]+e[9]*e[9]+e[10]*e[10];return Math.sqrt(Math.max(t,n,s))}makeTranslation(e,t,n){return e.isVector3?this.set(1,0,0,e.x,0,1,0,e.y,0,0,1,e.z,0,0,0,1):this.set(1,0,0,e,0,1,0,t,0,0,1,n,0,0,0,1),this}makeRotationX(e){let t=Math.cos(e),n=Math.sin(e);return this.set(1,0,0,0,0,t,-n,0,0,n,t,0,0,0,0,1),this}makeRotationY(e){let t=Math.cos(e),n=Math.sin(e);return this.set(t,0,n,0,0,1,0,0,-n,0,t,0,0,0,0,1),this}makeRotationZ(e){let t=Math.cos(e),n=Math.sin(e);return this.set(t,-n,0,0,n,t,0,0,0,0,1,0,0,0,0,1),this}makeRotationAxis(e,t){let n=Math.cos(t),s=Math.sin(t),r=1-n,a=e.x,o=e.y,l=e.z,d=r*a,c=r*o;return this.set(d*a+n,d*o-s*l,d*l+s*o,0,d*o+s*l,c*o+n,c*l-s*a,0,d*l-s*o,c*l+s*a,r*l*l+n,0,0,0,0,1),this}makeScale(e,t,n){return this.set(e,0,0,0,0,t,0,0,0,0,n,0,0,0,0,1),this}makeShear(e,t,n,s,r,a){return this.set(1,n,r,0,e,1,a,0,t,s,1,0,0,0,0,1),this}compose(e,t,n){let s=this.elements,r=t._x,a=t._y,o=t._z,l=t._w,d=r+r,c=a+a,h=o+o,u=r*d,p=r*c,x=r*h,g=a*c,m=a*h,f=o*h,_=l*d,y=l*c,M=l*h,B=n.x,T=n.y,A=n.z;return s[0]=(1-(g+f))*B,s[1]=(p+M)*B,s[2]=(x-y)*B,s[3]=0,s[4]=(p-M)*T,s[5]=(1-(u+f))*T,s[6]=(m+_)*T,s[7]=0,s[8]=(x+y)*A,s[9]=(m-_)*A,s[10]=(1-(u+g))*A,s[11]=0,s[12]=e.x,s[13]=e.y,s[14]=e.z,s[15]=1,this}decompose(e,t,n){let s=this.elements,r=xi.set(s[0],s[1],s[2]).length(),a=xi.set(s[4],s[5],s[6]).length(),o=xi.set(s[8],s[9],s[10]).length();this.determinant()<0&&(r=-r),e.x=s[12],e.y=s[13],e.z=s[14],Qt.copy(this);let d=1/r,c=1/a,h=1/o;return Qt.elements[0]*=d,Qt.elements[1]*=d,Qt.elements[2]*=d,Qt.elements[4]*=c,Qt.elements[5]*=c,Qt.elements[6]*=c,Qt.elements[8]*=h,Qt.elements[9]*=h,Qt.elements[10]*=h,t.setFromRotationMatrix(Qt),n.x=r,n.y=a,n.z=o,this}makePerspective(e,t,n,s,r,a,o=En){let l=this.elements,d=2*r/(t-e),c=2*r/(n-s),h=(t+e)/(t-e),u=(n+s)/(n-s),p,x;if(o===En)p=-(a+r)/(a-r),x=-2*a*r/(a-r);else if(o===tr)p=-a/(a-r),x=-a*r/(a-r);else throw new Error("THREE.Matrix4.makePerspective(): Invalid coordinate system: "+o);return l[0]=d,l[4]=0,l[8]=h,l[12]=0,l[1]=0,l[5]=c,l[9]=u,l[13]=0,l[2]=0,l[6]=0,l[10]=p,l[14]=x,l[3]=0,l[7]=0,l[11]=-1,l[15]=0,this}makeOrthographic(e,t,n,s,r,a,o=En){let l=this.elements,d=1/(t-e),c=1/(n-s),h=1/(a-r),u=(t+e)*d,p=(n+s)*c,x,g;if(o===En)x=(a+r)*h,g=-2*h;else if(o===tr)x=r*h,g=-1*h;else throw new Error("THREE.Matrix4.makeOrthographic(): Invalid coordinate system: "+o);return l[0]=2*d,l[4]=0,l[8]=0,l[12]=-u,l[1]=0,l[5]=2*c,l[9]=0,l[13]=-p,l[2]=0,l[6]=0,l[10]=g,l[14]=-x,l[3]=0,l[7]=0,l[11]=0,l[15]=1,this}equals(e){let t=this.elements,n=e.elements;for(let s=0;s<16;s++)if(t[s]!==n[s])return!1;return!0}fromArray(e,t=0){for(let n=0;n<16;n++)this.elements[n]=e[n+t];return this}toArray(e=[],t=0){let n=this.elements;return e[t]=n[0],e[t+1]=n[1],e[t+2]=n[2],e[t+3]=n[3],e[t+4]=n[4],e[t+5]=n[5],e[t+6]=n[6],e[t+7]=n[7],e[t+8]=n[8],e[t+9]=n[9],e[t+10]=n[10],e[t+11]=n[11],e[t+12]=n[12],e[t+13]=n[13],e[t+14]=n[14],e[t+15]=n[15],e}},xi=new L,Qt=new Ke,Lh=new L(0,0,0),Ih=new L(1,1,1),Rn=new L,Rs=new L,Vt=new L,Fl=new Ke,Nl=new Mt,Nn=class i{constructor(e=0,t=0,n=0,s=i.DEFAULT_ORDER){this.isEuler=!0,this._x=e,this._y=t,this._z=n,this._order=s}get x(){return this._x}set x(e){this._x=e,this._onChangeCallback()}get y(){return this._y}set y(e){this._y=e,this._onChangeCallback()}get z(){return this._z}set z(e){this._z=e,this._onChangeCallback()}get order(){return this._order}set order(e){this._order=e,this._onChangeCallback()}set(e,t,n,s=this._order){return this._x=e,this._y=t,this._z=n,this._order=s,this._onChangeCallback(),this}clone(){return new this.constructor(this._x,this._y,this._z,this._order)}copy(e){return this._x=e._x,this._y=e._y,this._z=e._z,this._order=e._order,this._onChangeCallback(),this}setFromRotationMatrix(e,t=this._order,n=!0){let s=e.elements,r=s[0],a=s[4],o=s[8],l=s[1],d=s[5],c=s[9],h=s[2],u=s[6],p=s[10];switch(t){case"XYZ":this._y=Math.asin(_t(o,-1,1)),Math.abs(o)<.9999999?(this._x=Math.atan2(-c,p),this._z=Math.atan2(-a,r)):(this._x=Math.atan2(u,d),this._z=0);break;case"YXZ":this._x=Math.asin(-_t(c,-1,1)),Math.abs(c)<.9999999?(this._y=Math.atan2(o,p),this._z=Math.atan2(l,d)):(this._y=Math.atan2(-h,r),this._z=0);break;case"ZXY":this._x=Math.asin(_t(u,-1,1)),Math.abs(u)<.9999999?(this._y=Math.atan2(-h,p),this._z=Math.atan2(-a,d)):(this._y=0,this._z=Math.atan2(l,r));break;case"ZYX":this._y=Math.asin(-_t(h,-1,1)),Math.abs(h)<.9999999?(this._x=Math.atan2(u,p),this._z=Math.atan2(l,r)):(this._x=0,this._z=Math.atan2(-a,d));break;case"YZX":this._z=Math.asin(_t(l,-1,1)),Math.abs(l)<.9999999?(this._x=Math.atan2(-c,d),this._y=Math.atan2(-h,r)):(this._x=0,this._y=Math.atan2(o,p));break;case"XZY":this._z=Math.asin(-_t(a,-1,1)),Math.abs(a)<.9999999?(this._x=Math.atan2(u,d),this._y=Math.atan2(o,r)):(this._x=Math.atan2(-c,p),this._y=0);break;default:console.warn("THREE.Euler: .setFromRotationMatrix() encountered an unknown order: "+t)}return this._order=t,n===!0&&this._onChangeCallback(),this}setFromQuaternion(e,t,n){return Fl.makeRotationFromQuaternion(e),this.setFromRotationMatrix(Fl,t,n)}setFromVector3(e,t=this._order){return this.set(e.x,e.y,e.z,t)}reorder(e){return Nl.setFromEuler(this),this.setFromQuaternion(Nl,e)}equals(e){return e._x===this._x&&e._y===this._y&&e._z===this._z&&e._order===this._order}fromArray(e){return this._x=e[0],this._y=e[1],this._z=e[2],e[3]!==void 0&&(this._order=e[3]),this._onChangeCallback(),this}toArray(e=[],t=0){return e[t]=this._x,e[t+1]=this._y,e[t+2]=this._z,e[t+3]=this._order,e}_onChange(e){return this._onChangeCallback=e,this}_onChangeCallback(){}*[Symbol.iterator](){yield this._x,yield this._y,yield this._z,yield this._order}};Nn.DEFAULT_ORDER="XYZ";var ss=class{constructor(){this.mask=1}set(e){this.mask=(1<<e|0)>>>0}enable(e){this.mask|=1<<e|0}enableAll(){this.mask=-1}toggle(e){this.mask^=1<<e|0}disable(e){this.mask&=~(1<<e|0)}disableAll(){this.mask=0}test(e){return(this.mask&e.mask)!==0}isEnabled(e){return(this.mask&(1<<e|0))!==0}},Ph=0,Ul=new L,gi=new Mt,yn=new Ke,Bs=new L,$i=new L,Fh=new L,Nh=new Mt,Ol=new L(1,0,0),kl=new L(0,1,0),Hl=new L(0,0,1),Uh={type:"added"},Oh={type:"removed"},Pt=class i extends un{constructor(){super(),this.isObject3D=!0,Object.defineProperty(this,"id",{value:Ph++}),this.uuid=zi(),this.name="",this.type="Object3D",this.parent=null,this.children=[],this.up=i.DEFAULT_UP.clone();let e=new L,t=new Nn,n=new Mt,s=new L(1,1,1);function r(){n.setFromEuler(t,!1)}function a(){t.setFromQuaternion(n,void 0,!1)}t._onChange(r),n._onChange(a),Object.defineProperties(this,{position:{configurable:!0,enumerable:!0,value:e},rotation:{configurable:!0,enumerable:!0,value:t},quaternion:{configurable:!0,enumerable:!0,value:n},scale:{configurable:!0,enumerable:!0,value:s},modelViewMatrix:{value:new Ke},normalMatrix:{value:new Oe}}),this.matrix=new Ke,this.matrixWorld=new Ke,this.matrixAutoUpdate=i.DEFAULT_MATRIX_AUTO_UPDATE,this.matrixWorldAutoUpdate=i.DEFAULT_MATRIX_WORLD_AUTO_UPDATE,this.matrixWorldNeedsUpdate=!1,this.layers=new ss,this.visible=!0,this.castShadow=!1,this.receiveShadow=!1,this.frustumCulled=!0,this.renderOrder=0,this.animations=[],this.userData={}}onBeforeShadow(){}onAfterShadow(){}onBeforeRender(){}onAfterRender(){}applyMatrix4(e){this.matrixAutoUpdate&&this.updateMatrix(),this.matrix.premultiply(e),this.matrix.decompose(this.position,this.quaternion,this.scale)}applyQuaternion(e){return this.quaternion.premultiply(e),this}setRotationFromAxisAngle(e,t){this.quaternion.setFromAxisAngle(e,t)}setRotationFromEuler(e){this.quaternion.setFromEuler(e,!0)}setRotationFromMatrix(e){this.quaternion.setFromRotationMatrix(e)}setRotationFromQuaternion(e){this.quaternion.copy(e)}rotateOnAxis(e,t){return gi.setFromAxisAngle(e,t),this.quaternion.multiply(gi),this}rotateOnWorldAxis(e,t){return gi.setFromAxisAngle(e,t),this.quaternion.premultiply(gi),this}rotateX(e){return this.rotateOnAxis(Ol,e)}rotateY(e){return this.rotateOnAxis(kl,e)}rotateZ(e){return this.rotateOnAxis(Hl,e)}translateOnAxis(e,t){return Ul.copy(e).applyQuaternion(this.quaternion),this.position.add(Ul.multiplyScalar(t)),this}translateX(e){return this.translateOnAxis(Ol,e)}translateY(e){return this.translateOnAxis(kl,e)}translateZ(e){return this.translateOnAxis(Hl,e)}localToWorld(e){return this.updateWorldMatrix(!0,!1),e.applyMatrix4(this.matrixWorld)}worldToLocal(e){return this.updateWorldMatrix(!0,!1),e.applyMatrix4(yn.copy(this.matrixWorld).invert())}lookAt(e,t,n){e.isVector3?Bs.copy(e):Bs.set(e,t,n);let s=this.parent;this.updateWorldMatrix(!0,!1),$i.setFromMatrixPosition(this.matrixWorld),this.isCamera||this.isLight?yn.lookAt($i,Bs,this.up):yn.lookAt(Bs,$i,this.up),this.quaternion.setFromRotationMatrix(yn),s&&(yn.extractRotation(s.matrixWorld),gi.setFromRotationMatrix(yn),this.quaternion.premultiply(gi.invert()))}add(e){if(arguments.length>1){for(let t=0;t<arguments.length;t++)this.add(arguments[t]);return this}return e===this?(console.error("THREE.Object3D.add: object can't be added as a child of itself.",e),this):(e&&e.isObject3D?(e.parent!==null&&e.parent.remove(e),e.parent=this,this.children.push(e),e.dispatchEvent(Uh)):console.error("THREE.Object3D.add: object not an instance of THREE.Object3D.",e),this)}remove(e){if(arguments.length>1){for(let n=0;n<arguments.length;n++)this.remove(arguments[n]);return this}let t=this.children.indexOf(e);return t!==-1&&(e.parent=null,this.children.splice(t,1),e.dispatchEvent(Oh)),this}removeFromParent(){let e=this.parent;return e!==null&&e.remove(this),this}clear(){return this.remove(...this.children)}attach(e){return this.updateWorldMatrix(!0,!1),yn.copy(this.matrixWorld).invert(),e.parent!==null&&(e.parent.updateWorldMatrix(!0,!1),yn.multiply(e.parent.matrixWorld)),e.applyMatrix4(yn),this.add(e),e.updateWorldMatrix(!1,!0),this}getObjectById(e){return this.getObjectByProperty("id",e)}getObjectByName(e){return this.getObjectByProperty("name",e)}getObjectByProperty(e,t){if(this[e]===t)return this;for(let n=0,s=this.children.length;n<s;n++){let a=this.children[n].getObjectByProperty(e,t);if(a!==void 0)return a}}getObjectsByProperty(e,t,n=[]){this[e]===t&&n.push(this);let s=this.children;for(let r=0,a=s.length;r<a;r++)s[r].getObjectsByProperty(e,t,n);return n}getWorldPosition(e){return this.updateWorldMatrix(!0,!1),e.setFromMatrixPosition(this.matrixWorld)}getWorldQuaternion(e){return this.updateWorldMatrix(!0,!1),this.matrixWorld.decompose($i,e,Fh),e}getWorldScale(e){return this.updateWorldMatrix(!0,!1),this.matrixWorld.decompose($i,Nh,e),e}getWorldDirection(e){this.updateWorldMatrix(!0,!1);let t=this.matrixWorld.elements;return e.set(t[8],t[9],t[10]).normalize()}raycast(){}traverse(e){e(this);let t=this.children;for(let n=0,s=t.length;n<s;n++)t[n].traverse(e)}traverseVisible(e){if(this.visible===!1)return;e(this);let t=this.children;for(let n=0,s=t.length;n<s;n++)t[n].traverseVisible(e)}traverseAncestors(e){let t=this.parent;t!==null&&(e(t),t.traverseAncestors(e))}updateMatrix(){this.matrix.compose(this.position,this.quaternion,this.scale),this.matrixWorldNeedsUpdate=!0}updateMatrixWorld(e){this.matrixAutoUpdate&&this.updateMatrix(),(this.matrixWorldNeedsUpdate||e)&&(this.parent===null?this.matrixWorld.copy(this.matrix):this.matrixWorld.multiplyMatrices(this.parent.matrixWorld,this.matrix),this.matrixWorldNeedsUpdate=!1,e=!0);let t=this.children;for(let n=0,s=t.length;n<s;n++){let r=t[n];(r.matrixWorldAutoUpdate===!0||e===!0)&&r.updateMatrixWorld(e)}}updateWorldMatrix(e,t){let n=this.parent;if(e===!0&&n!==null&&n.matrixWorldAutoUpdate===!0&&n.updateWorldMatrix(!0,!1),this.matrixAutoUpdate&&this.updateMatrix(),this.parent===null?this.matrixWorld.copy(this.matrix):this.matrixWorld.multiplyMatrices(this.parent.matrixWorld,this.matrix),t===!0){let s=this.children;for(let r=0,a=s.length;r<a;r++){let o=s[r];o.matrixWorldAutoUpdate===!0&&o.updateWorldMatrix(!1,!0)}}}toJSON(e){let t=e===void 0||typeof e=="string",n={};t&&(e={geometries:{},materials:{},textures:{},images:{},shapes:{},skeletons:{},animations:{},nodes:{}},n.metadata={version:4.6,type:"Object",generator:"Object3D.toJSON"});let s={};s.uuid=this.uuid,s.type=this.type,this.name!==""&&(s.name=this.name),this.castShadow===!0&&(s.castShadow=!0),this.receiveShadow===!0&&(s.receiveShadow=!0),this.visible===!1&&(s.visible=!1),this.frustumCulled===!1&&(s.frustumCulled=!1),this.renderOrder!==0&&(s.renderOrder=this.renderOrder),Object.keys(this.userData).length>0&&(s.userData=this.userData),s.layers=this.layers.mask,s.matrix=this.matrix.toArray(),s.up=this.up.toArray(),this.matrixAutoUpdate===!1&&(s.matrixAutoUpdate=!1),this.isInstancedMesh&&(s.type="InstancedMesh",s.count=this.count,s.instanceMatrix=this.instanceMatrix.toJSON(),this.instanceColor!==null&&(s.instanceColor=this.instanceColor.toJSON())),this.isBatchedMesh&&(s.type="BatchedMesh",s.perObjectFrustumCulled=this.perObjectFrustumCulled,s.sortObjects=this.sortObjects,s.drawRanges=this._drawRanges,s.reservedRanges=this._reservedRanges,s.visibility=this._visibility,s.active=this._active,s.bounds=this._bounds.map(o=>({boxInitialized:o.boxInitialized,boxMin:o.box.min.toArray(),boxMax:o.box.max.toArray(),sphereInitialized:o.sphereInitialized,sphereRadius:o.sphere.radius,sphereCenter:o.sphere.center.toArray()})),s.maxGeometryCount=this._maxGeometryCount,s.maxVertexCount=this._maxVertexCount,s.maxIndexCount=this._maxIndexCount,s.geometryInitialized=this._geometryInitialized,s.geometryCount=this._geometryCount,s.matricesTexture=this._matricesTexture.toJSON(e),this.boundingSphere!==null&&(s.boundingSphere={center:s.boundingSphere.center.toArray(),radius:s.boundingSphere.radius}),this.boundingBox!==null&&(s.boundingBox={min:s.boundingBox.min.toArray(),max:s.boundingBox.max.toArray()}));function r(o,l){return o[l.uuid]===void 0&&(o[l.uuid]=l.toJSON(e)),l.uuid}if(this.isScene)this.background&&(this.background.isColor?s.background=this.background.toJSON():this.background.isTexture&&(s.background=this.background.toJSON(e).uuid)),this.environment&&this.environment.isTexture&&this.environment.isRenderTargetTexture!==!0&&(s.environment=this.environment.toJSON(e).uuid);else if(this.isMesh||this.isLine||this.isPoints){s.geometry=r(e.geometries,this.geometry);let o=this.geometry.parameters;if(o!==void 0&&o.shapes!==void 0){let l=o.shapes;if(Array.isArray(l))for(let d=0,c=l.length;d<c;d++){let h=l[d];r(e.shapes,h)}else r(e.shapes,l)}}if(this.isSkinnedMesh&&(s.bindMode=this.bindMode,s.bindMatrix=this.bindMatrix.toArray(),this.skeleton!==void 0&&(r(e.skeletons,this.skeleton),s.skeleton=this.skeleton.uuid)),this.material!==void 0)if(Array.isArray(this.material)){let o=[];for(let l=0,d=this.material.length;l<d;l++)o.push(r(e.materials,this.material[l]));s.material=o}else s.material=r(e.materials,this.material);if(this.children.length>0){s.children=[];for(let o=0;o<this.children.length;o++)s.children.push(this.children[o].toJSON(e).object)}if(this.animations.length>0){s.animations=[];for(let o=0;o<this.animations.length;o++){let l=this.animations[o];s.animations.push(r(e.animations,l))}}if(t){let o=a(e.geometries),l=a(e.materials),d=a(e.textures),c=a(e.images),h=a(e.shapes),u=a(e.skeletons),p=a(e.animations),x=a(e.nodes);o.length>0&&(n.geometries=o),l.length>0&&(n.materials=l),d.length>0&&(n.textures=d),c.length>0&&(n.images=c),h.length>0&&(n.shapes=h),u.length>0&&(n.skeletons=u),p.length>0&&(n.animations=p),x.length>0&&(n.nodes=x)}return n.object=s,n;function a(o){let l=[];for(let d in o){let c=o[d];delete c.metadata,l.push(c)}return l}}clone(e){return new this.constructor().copy(this,e)}copy(e,t=!0){if(this.name=e.name,this.up.copy(e.up),this.position.copy(e.position),this.rotation.order=e.rotation.order,this.quaternion.copy(e.quaternion),this.scale.copy(e.scale),this.matrix.copy(e.matrix),this.matrixWorld.copy(e.matrixWorld),this.matrixAutoUpdate=e.matrixAutoUpdate,this.matrixWorldAutoUpdate=e.matrixWorldAutoUpdate,this.matrixWorldNeedsUpdate=e.matrixWorldNeedsUpdate,this.layers.mask=e.layers.mask,this.visible=e.visible,this.castShadow=e.castShadow,this.receiveShadow=e.receiveShadow,this.frustumCulled=e.frustumCulled,this.renderOrder=e.renderOrder,this.animations=e.animations.slice(),this.userData=JSON.parse(JSON.stringify(e.userData)),t===!0)for(let n=0;n<e.children.length;n++){let s=e.children[n];this.add(s.clone())}return this}};Pt.DEFAULT_UP=new L(0,1,0);Pt.DEFAULT_MATRIX_AUTO_UPDATE=!0;Pt.DEFAULT_MATRIX_WORLD_AUTO_UPDATE=!0;var en=new L,Sn=new L,la=new L,bn=new L,yi=new L,Si=new L,Gl=new L,da=new L,ca=new L,ua=new L,Ds=!1,Ri=class i{constructor(e=new L,t=new L,n=new L){this.a=e,this.b=t,this.c=n}static getNormal(e,t,n,s){s.subVectors(n,t),en.subVectors(e,t),s.cross(en);let r=s.lengthSq();return r>0?s.multiplyScalar(1/Math.sqrt(r)):s.set(0,0,0)}static getBarycoord(e,t,n,s,r){en.subVectors(s,t),Sn.subVectors(n,t),la.subVectors(e,t);let a=en.dot(en),o=en.dot(Sn),l=en.dot(la),d=Sn.dot(Sn),c=Sn.dot(la),h=a*d-o*o;if(h===0)return r.set(0,0,0),null;let u=1/h,p=(d*l-o*c)*u,x=(a*c-o*l)*u;return r.set(1-p-x,x,p)}static containsPoint(e,t,n,s){return this.getBarycoord(e,t,n,s,bn)===null?!1:bn.x>=0&&bn.y>=0&&bn.x+bn.y<=1}static getUV(e,t,n,s,r,a,o,l){return Ds===!1&&(console.warn("THREE.Triangle.getUV() has been renamed to THREE.Triangle.getInterpolation()."),Ds=!0),this.getInterpolation(e,t,n,s,r,a,o,l)}static getInterpolation(e,t,n,s,r,a,o,l){return this.getBarycoord(e,t,n,s,bn)===null?(l.x=0,l.y=0,"z"in l&&(l.z=0),"w"in l&&(l.w=0),null):(l.setScalar(0),l.addScaledVector(r,bn.x),l.addScaledVector(a,bn.y),l.addScaledVector(o,bn.z),l)}static isFrontFacing(e,t,n,s){return en.subVectors(n,t),Sn.subVectors(e,t),en.cross(Sn).dot(s)<0}set(e,t,n){return this.a.copy(e),this.b.copy(t),this.c.copy(n),this}setFromPointsAndIndices(e,t,n,s){return this.a.copy(e[t]),this.b.copy(e[n]),this.c.copy(e[s]),this}setFromAttributeAndIndices(e,t,n,s){return this.a.fromBufferAttribute(e,t),this.b.fromBufferAttribute(e,n),this.c.fromBufferAttribute(e,s),this}clone(){return new this.constructor().copy(this)}copy(e){return this.a.copy(e.a),this.b.copy(e.b),this.c.copy(e.c),this}getArea(){return en.subVectors(this.c,this.b),Sn.subVectors(this.a,this.b),en.cross(Sn).length()*.5}getMidpoint(e){return e.addVectors(this.a,this.b).add(this.c).multiplyScalar(1/3)}getNormal(e){return i.getNormal(this.a,this.b,this.c,e)}getPlane(e){return e.setFromCoplanarPoints(this.a,this.b,this.c)}getBarycoord(e,t){return i.getBarycoord(e,this.a,this.b,this.c,t)}getUV(e,t,n,s,r){return Ds===!1&&(console.warn("THREE.Triangle.getUV() has been renamed to THREE.Triangle.getInterpolation()."),Ds=!0),i.getInterpolation(e,this.a,this.b,this.c,t,n,s,r)}getInterpolation(e,t,n,s,r){return i.getInterpolation(e,this.a,this.b,this.c,t,n,s,r)}containsPoint(e){return i.containsPoint(e,this.a,this.b,this.c)}isFrontFacing(e){return i.isFrontFacing(this.a,this.b,this.c,e)}intersectsBox(e){return e.intersectsTriangle(this)}closestPointToPoint(e,t){let n=this.a,s=this.b,r=this.c,a,o;yi.subVectors(s,n),Si.subVectors(r,n),da.subVectors(e,n);let l=yi.dot(da),d=Si.dot(da);if(l<=0&&d<=0)return t.copy(n);ca.subVectors(e,s);let c=yi.dot(ca),h=Si.dot(ca);if(c>=0&&h<=c)return t.copy(s);let u=l*h-c*d;if(u<=0&&l>=0&&c<=0)return a=l/(l-c),t.copy(n).addScaledVector(yi,a);ua.subVectors(e,r);let p=yi.dot(ua),x=Si.dot(ua);if(x>=0&&p<=x)return t.copy(r);let g=p*d-l*x;if(g<=0&&d>=0&&x<=0)return o=d/(d-x),t.copy(n).addScaledVector(Si,o);let m=c*x-p*h;if(m<=0&&h-c>=0&&p-x>=0)return Gl.subVectors(r,s),o=(h-c)/(h-c+(p-x)),t.copy(s).addScaledVector(Gl,o);let f=1/(m+g+u);return a=g*f,o=u*f,t.copy(n).addScaledVector(yi,a).addScaledVector(Si,o)}equals(e){return e.a.equals(this.a)&&e.b.equals(this.b)&&e.c.equals(this.c)}},Nd={aliceblue:15792383,antiquewhite:16444375,aqua:65535,aquamarine:8388564,azure:15794175,beige:16119260,bisque:16770244,black:0,blanchedalmond:16772045,blue:255,blueviolet:9055202,brown:10824234,burlywood:14596231,cadetblue:6266528,chartreuse:8388352,chocolate:13789470,coral:16744272,cornflowerblue:6591981,cornsilk:16775388,crimson:14423100,cyan:65535,darkblue:139,darkcyan:35723,darkgoldenrod:12092939,darkgray:11119017,darkgreen:25600,darkgrey:11119017,darkkhaki:12433259,darkmagenta:9109643,darkolivegreen:5597999,darkorange:16747520,darkorchid:10040012,darkred:9109504,darksalmon:15308410,darkseagreen:9419919,darkslateblue:4734347,darkslategray:3100495,darkslategrey:3100495,darkturquoise:52945,darkviolet:9699539,deeppink:16716947,deepskyblue:49151,dimgray:6908265,dimgrey:6908265,dodgerblue:2003199,firebrick:11674146,floralwhite:16775920,forestgreen:2263842,fuchsia:16711935,gainsboro:14474460,ghostwhite:16316671,gold:16766720,goldenrod:14329120,gray:8421504,green:32768,greenyellow:11403055,grey:8421504,honeydew:15794160,hotpink:16738740,indianred:13458524,indigo:4915330,ivory:16777200,khaki:15787660,lavender:15132410,lavenderblush:16773365,lawngreen:8190976,lemonchiffon:16775885,lightblue:11393254,lightcoral:15761536,lightcyan:14745599,lightgoldenrodyellow:16448210,lightgray:13882323,lightgreen:9498256,lightgrey:13882323,lightpink:16758465,lightsalmon:16752762,lightseagreen:2142890,lightskyblue:8900346,lightslategray:7833753,lightslategrey:7833753,lightsteelblue:11584734,lightyellow:16777184,lime:65280,limegreen:3329330,linen:16445670,magenta:16711935,maroon:8388608,mediumaquamarine:6737322,mediumblue:205,mediumorchid:12211667,mediumpurple:9662683,mediumseagreen:3978097,mediumslateblue:8087790,mediumspringgreen:64154,mediumturquoise:4772300,mediumvioletred:13047173,midnightblue:1644912,mintcream:16121850,mistyrose:16770273,moccasin:16770229,navajowhite:16768685,navy:128,oldlace:16643558,olive:8421376,olivedrab:7048739,orange:16753920,orangered:16729344,orchid:14315734,palegoldenrod:15657130,palegreen:10025880,paleturquoise:11529966,palevioletred:14381203,papayawhip:16773077,peachpuff:16767673,peru:13468991,pink:16761035,plum:14524637,powderblue:11591910,purple:8388736,rebeccapurple:6697881,red:16711680,rosybrown:12357519,royalblue:4286945,saddlebrown:9127187,salmon:16416882,sandybrown:16032864,seagreen:3050327,seashell:16774638,sienna:10506797,silver:12632256,skyblue:8900331,slateblue:6970061,slategray:7372944,slategrey:7372944,snow:16775930,springgreen:65407,steelblue:4620980,tan:13808780,teal:32896,thistle:14204888,tomato:16737095,turquoise:4251856,violet:15631086,wheat:16113331,white:16777215,whitesmoke:16119285,yellow:16776960,yellowgreen:10145074},Bn={h:0,s:0,l:0},Ls={h:0,s:0,l:0};function ha(i,e,t){return t<0&&(t+=1),t>1&&(t-=1),t<1/6?i+(e-i)*6*t:t<1/2?e:t<2/3?i+(e-i)*6*(2/3-t):i}var Ge=class{constructor(e,t,n){return this.isColor=!0,this.r=1,this.g=1,this.b=1,this.set(e,t,n)}set(e,t,n){if(t===void 0&&n===void 0){let s=e;s&&s.isColor?this.copy(s):typeof s=="number"?this.setHex(s):typeof s=="string"&&this.setStyle(s)}else this.setRGB(e,t,n);return this}setScalar(e){return this.r=e,this.g=e,this.b=e,this}setHex(e,t=bt){return e=Math.floor(e),this.r=(e>>16&255)/255,this.g=(e>>8&255)/255,this.b=(e&255)/255,je.toWorkingColorSpace(this,t),this}setRGB(e,t,n,s=je.workingColorSpace){return this.r=e,this.g=t,this.b=n,je.toWorkingColorSpace(this,s),this}setHSL(e,t,n,s=je.workingColorSpace){if(e=uo(e,1),t=_t(t,0,1),n=_t(n,0,1),t===0)this.r=this.g=this.b=n;else{let r=n<=.5?n*(1+t):n+t-n*t,a=2*n-r;this.r=ha(a,r,e+1/3),this.g=ha(a,r,e),this.b=ha(a,r,e-1/3)}return je.toWorkingColorSpace(this,s),this}setStyle(e,t=bt){function n(r){r!==void 0&&parseFloat(r)<1&&console.warn("THREE.Color: Alpha component of "+e+" will be ignored.")}let s;if(s=/^(\w+)\(([^\)]*)\)/.exec(e)){let r,a=s[1],o=s[2];switch(a){case"rgb":case"rgba":if(r=/^\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*(?:,\s*(\d*\.?\d+)\s*)?$/.exec(o))return n(r[4]),this.setRGB(Math.min(255,parseInt(r[1],10))/255,Math.min(255,parseInt(r[2],10))/255,Math.min(255,parseInt(r[3],10))/255,t);if(r=/^\s*(\d+)\%\s*,\s*(\d+)\%\s*,\s*(\d+)\%\s*(?:,\s*(\d*\.?\d+)\s*)?$/.exec(o))return n(r[4]),this.setRGB(Math.min(100,parseInt(r[1],10))/100,Math.min(100,parseInt(r[2],10))/100,Math.min(100,parseInt(r[3],10))/100,t);break;case"hsl":case"hsla":if(r=/^\s*(\d*\.?\d+)\s*,\s*(\d*\.?\d+)\%\s*,\s*(\d*\.?\d+)\%\s*(?:,\s*(\d*\.?\d+)\s*)?$/.exec(o))return n(r[4]),this.setHSL(parseFloat(r[1])/360,parseFloat(r[2])/100,parseFloat(r[3])/100,t);break;default:console.warn("THREE.Color: Unknown color model "+e)}}else if(s=/^\#([A-Fa-f\d]+)$/.exec(e)){let r=s[1],a=r.length;if(a===3)return this.setRGB(parseInt(r.charAt(0),16)/15,parseInt(r.charAt(1),16)/15,parseInt(r.charAt(2),16)/15,t);if(a===6)return this.setHex(parseInt(r,16),t);console.warn("THREE.Color: Invalid hex color "+e)}else if(e&&e.length>0)return this.setColorName(e,t);return this}setColorName(e,t=bt){let n=Nd[e.toLowerCase()];return n!==void 0?this.setHex(n,t):console.warn("THREE.Color: Unknown color "+e),this}clone(){return new this.constructor(this.r,this.g,this.b)}copy(e){return this.r=e.r,this.g=e.g,this.b=e.b,this}copySRGBToLinear(e){return this.r=Ii(e.r),this.g=Ii(e.g),this.b=Ii(e.b),this}copyLinearToSRGB(e){return this.r=ea(e.r),this.g=ea(e.g),this.b=ea(e.b),this}convertSRGBToLinear(){return this.copySRGBToLinear(this),this}convertLinearToSRGB(){return this.copyLinearToSRGB(this),this}getHex(e=bt){return je.fromWorkingColorSpace(vt.copy(this),e),Math.round(_t(vt.r*255,0,255))*65536+Math.round(_t(vt.g*255,0,255))*256+Math.round(_t(vt.b*255,0,255))}getHexString(e=bt){return("000000"+this.getHex(e).toString(16)).slice(-6)}getHSL(e,t=je.workingColorSpace){je.fromWorkingColorSpace(vt.copy(this),t);let n=vt.r,s=vt.g,r=vt.b,a=Math.max(n,s,r),o=Math.min(n,s,r),l,d,c=(o+a)/2;if(o===a)l=0,d=0;else{let h=a-o;switch(d=c<=.5?h/(a+o):h/(2-a-o),a){case n:l=(s-r)/h+(s<r?6:0);break;case s:l=(r-n)/h+2;break;case r:l=(n-s)/h+4;break}l/=6}return e.h=l,e.s=d,e.l=c,e}getRGB(e,t=je.workingColorSpace){return je.fromWorkingColorSpace(vt.copy(this),t),e.r=vt.r,e.g=vt.g,e.b=vt.b,e}getStyle(e=bt){je.fromWorkingColorSpace(vt.copy(this),e);let t=vt.r,n=vt.g,s=vt.b;return e!==bt?`color(${e} ${t.toFixed(3)} ${n.toFixed(3)} ${s.toFixed(3)})`:`rgb(${Math.round(t*255)},${Math.round(n*255)},${Math.round(s*255)})`}offsetHSL(e,t,n){return this.getHSL(Bn),this.setHSL(Bn.h+e,Bn.s+t,Bn.l+n)}add(e){return this.r+=e.r,this.g+=e.g,this.b+=e.b,this}addColors(e,t){return this.r=e.r+t.r,this.g=e.g+t.g,this.b=e.b+t.b,this}addScalar(e){return this.r+=e,this.g+=e,this.b+=e,this}sub(e){return this.r=Math.max(0,this.r-e.r),this.g=Math.max(0,this.g-e.g),this.b=Math.max(0,this.b-e.b),this}multiply(e){return this.r*=e.r,this.g*=e.g,this.b*=e.b,this}multiplyScalar(e){return this.r*=e,this.g*=e,this.b*=e,this}lerp(e,t){return this.r+=(e.r-this.r)*t,this.g+=(e.g-this.g)*t,this.b+=(e.b-this.b)*t,this}lerpColors(e,t,n){return this.r=e.r+(t.r-e.r)*n,this.g=e.g+(t.g-e.g)*n,this.b=e.b+(t.b-e.b)*n,this}lerpHSL(e,t){this.getHSL(Bn),e.getHSL(Ls);let n=Qi(Bn.h,Ls.h,t),s=Qi(Bn.s,Ls.s,t),r=Qi(Bn.l,Ls.l,t);return this.setHSL(n,s,r),this}setFromVector3(e){return this.r=e.x,this.g=e.y,this.b=e.z,this}applyMatrix3(e){let t=this.r,n=this.g,s=this.b,r=e.elements;return this.r=r[0]*t+r[3]*n+r[6]*s,this.g=r[1]*t+r[4]*n+r[7]*s,this.b=r[2]*t+r[5]*n+r[8]*s,this}equals(e){return e.r===this.r&&e.g===this.g&&e.b===this.b}fromArray(e,t=0){return this.r=e[t],this.g=e[t+1],this.b=e[t+2],this}toArray(e=[],t=0){return e[t]=this.r,e[t+1]=this.g,e[t+2]=this.b,e}fromBufferAttribute(e,t){return this.r=e.getX(t),this.g=e.getY(t),this.b=e.getZ(t),this}toJSON(){return this.getHex()}*[Symbol.iterator](){yield this.r,yield this.g,yield this.b}},vt=new Ge;Ge.NAMES=Nd;var kh=0,Un=class extends un{constructor(){super(),this.isMaterial=!0,Object.defineProperty(this,"id",{value:kh++}),this.uuid=zi(),this.name="",this.type="Material",this.blending=Li,this.side=Fn,this.vertexColors=!1,this.opacity=1,this.transparent=!1,this.alphaHash=!1,this.blendSrc=va,this.blendDst=_a,this.blendEquation=Yn,this.blendSrcAlpha=null,this.blendDstAlpha=null,this.blendEquationAlpha=null,this.blendColor=new Ge(0,0,0),this.blendAlpha=0,this.depthFunc=js,this.depthTest=!0,this.depthWrite=!0,this.stencilWriteMask=255,this.stencilFunc=wl,this.stencilRef=0,this.stencilFuncMask=255,this.stencilFail=ui,this.stencilZFail=ui,this.stencilZPass=ui,this.stencilWrite=!1,this.clippingPlanes=null,this.clipIntersection=!1,this.clipShadows=!1,this.shadowSide=null,this.colorWrite=!0,this.precision=null,this.polygonOffset=!1,this.polygonOffsetFactor=0,this.polygonOffsetUnits=0,this.dithering=!1,this.alphaToCoverage=!1,this.premultipliedAlpha=!1,this.forceSinglePass=!1,this.visible=!0,this.toneMapped=!0,this.userData={},this.version=0,this._alphaTest=0}get alphaTest(){return this._alphaTest}set alphaTest(e){this._alphaTest>0!=e>0&&this.version++,this._alphaTest=e}onBuild(){}onBeforeRender(){}onBeforeCompile(){}customProgramCacheKey(){return this.onBeforeCompile.toString()}setValues(e){if(e!==void 0)for(let t in e){let n=e[t];if(n===void 0){console.warn(`THREE.Material: parameter '${t}' has value of undefined.`);continue}let s=this[t];if(s===void 0){console.warn(`THREE.Material: '${t}' is not a property of THREE.${this.type}.`);continue}s&&s.isColor?s.set(n):s&&s.isVector3&&n&&n.isVector3?s.copy(n):this[t]=n}}toJSON(e){let t=e===void 0||typeof e=="string";t&&(e={textures:{},images:{}});let n={metadata:{version:4.6,type:"Material",generator:"Material.toJSON"}};n.uuid=this.uuid,n.type=this.type,this.name!==""&&(n.name=this.name),this.color&&this.color.isColor&&(n.color=this.color.getHex()),this.roughness!==void 0&&(n.roughness=this.roughness),this.metalness!==void 0&&(n.metalness=this.metalness),this.sheen!==void 0&&(n.sheen=this.sheen),this.sheenColor&&this.sheenColor.isColor&&(n.sheenColor=this.sheenColor.getHex()),this.sheenRoughness!==void 0&&(n.sheenRoughness=this.sheenRoughness),this.emissive&&this.emissive.isColor&&(n.emissive=this.emissive.getHex()),this.emissiveIntensity&&this.emissiveIntensity!==1&&(n.emissiveIntensity=this.emissiveIntensity),this.specular&&this.specular.isColor&&(n.specular=this.specular.getHex()),this.specularIntensity!==void 0&&(n.specularIntensity=this.specularIntensity),this.specularColor&&this.specularColor.isColor&&(n.specularColor=this.specularColor.getHex()),this.shininess!==void 0&&(n.shininess=this.shininess),this.clearcoat!==void 0&&(n.clearcoat=this.clearcoat),this.clearcoatRoughness!==void 0&&(n.clearcoatRoughness=this.clearcoatRoughness),this.clearcoatMap&&this.clearcoatMap.isTexture&&(n.clearcoatMap=this.clearcoatMap.toJSON(e).uuid),this.clearcoatRoughnessMap&&this.clearcoatRoughnessMap.isTexture&&(n.clearcoatRoughnessMap=this.clearcoatRoughnessMap.toJSON(e).uuid),this.clearcoatNormalMap&&this.clearcoatNormalMap.isTexture&&(n.clearcoatNormalMap=this.clearcoatNormalMap.toJSON(e).uuid,n.clearcoatNormalScale=this.clearcoatNormalScale.toArray()),this.iridescence!==void 0&&(n.iridescence=this.iridescence),this.iridescenceIOR!==void 0&&(n.iridescenceIOR=this.iridescenceIOR),this.iridescenceThicknessRange!==void 0&&(n.iridescenceThicknessRange=this.iridescenceThicknessRange),this.iridescenceMap&&this.iridescenceMap.isTexture&&(n.iridescenceMap=this.iridescenceMap.toJSON(e).uuid),this.iridescenceThicknessMap&&this.iridescenceThicknessMap.isTexture&&(n.iridescenceThicknessMap=this.iridescenceThicknessMap.toJSON(e).uuid),this.anisotropy!==void 0&&(n.anisotropy=this.anisotropy),this.anisotropyRotation!==void 0&&(n.anisotropyRotation=this.anisotropyRotation),this.anisotropyMap&&this.anisotropyMap.isTexture&&(n.anisotropyMap=this.anisotropyMap.toJSON(e).uuid),this.map&&this.map.isTexture&&(n.map=this.map.toJSON(e).uuid),this.matcap&&this.matcap.isTexture&&(n.matcap=this.matcap.toJSON(e).uuid),this.alphaMap&&this.alphaMap.isTexture&&(n.alphaMap=this.alphaMap.toJSON(e).uuid),this.lightMap&&this.lightMap.isTexture&&(n.lightMap=this.lightMap.toJSON(e).uuid,n.lightMapIntensity=this.lightMapIntensity),this.aoMap&&this.aoMap.isTexture&&(n.aoMap=this.aoMap.toJSON(e).uuid,n.aoMapIntensity=this.aoMapIntensity),this.bumpMap&&this.bumpMap.isTexture&&(n.bumpMap=this.bumpMap.toJSON(e).uuid,n.bumpScale=this.bumpScale),this.normalMap&&this.normalMap.isTexture&&(n.normalMap=this.normalMap.toJSON(e).uuid,n.normalMapType=this.normalMapType,n.normalScale=this.normalScale.toArray()),this.displacementMap&&this.displacementMap.isTexture&&(n.displacementMap=this.displacementMap.toJSON(e).uuid,n.displacementScale=this.displacementScale,n.displacementBias=this.displacementBias),this.roughnessMap&&this.roughnessMap.isTexture&&(n.roughnessMap=this.roughnessMap.toJSON(e).uuid),this.metalnessMap&&this.metalnessMap.isTexture&&(n.metalnessMap=this.metalnessMap.toJSON(e).uuid),this.emissiveMap&&this.emissiveMap.isTexture&&(n.emissiveMap=this.emissiveMap.toJSON(e).uuid),this.specularMap&&this.specularMap.isTexture&&(n.specularMap=this.specularMap.toJSON(e).uuid),this.specularIntensityMap&&this.specularIntensityMap.isTexture&&(n.specularIntensityMap=this.specularIntensityMap.toJSON(e).uuid),this.specularColorMap&&this.specularColorMap.isTexture&&(n.specularColorMap=this.specularColorMap.toJSON(e).uuid),this.envMap&&this.envMap.isTexture&&(n.envMap=this.envMap.toJSON(e).uuid,this.combine!==void 0&&(n.combine=this.combine)),this.envMapIntensity!==void 0&&(n.envMapIntensity=this.envMapIntensity),this.reflectivity!==void 0&&(n.reflectivity=this.reflectivity),this.refractionRatio!==void 0&&(n.refractionRatio=this.refractionRatio),this.gradientMap&&this.gradientMap.isTexture&&(n.gradientMap=this.gradientMap.toJSON(e).uuid),this.transmission!==void 0&&(n.transmission=this.transmission),this.transmissionMap&&this.transmissionMap.isTexture&&(n.transmissionMap=this.transmissionMap.toJSON(e).uuid),this.thickness!==void 0&&(n.thickness=this.thickness),this.thicknessMap&&this.thicknessMap.isTexture&&(n.thicknessMap=this.thicknessMap.toJSON(e).uuid),this.attenuationDistance!==void 0&&this.attenuationDistance!==1/0&&(n.attenuationDistance=this.attenuationDistance),this.attenuationColor!==void 0&&(n.attenuationColor=this.attenuationColor.getHex()),this.size!==void 0&&(n.size=this.size),this.shadowSide!==null&&(n.shadowSide=this.shadowSide),this.sizeAttenuation!==void 0&&(n.sizeAttenuation=this.sizeAttenuation),this.blending!==Li&&(n.blending=this.blending),this.side!==Fn&&(n.side=this.side),this.vertexColors===!0&&(n.vertexColors=!0),this.opacity<1&&(n.opacity=this.opacity),this.transparent===!0&&(n.transparent=!0),this.blendSrc!==va&&(n.blendSrc=this.blendSrc),this.blendDst!==_a&&(n.blendDst=this.blendDst),this.blendEquation!==Yn&&(n.blendEquation=this.blendEquation),this.blendSrcAlpha!==null&&(n.blendSrcAlpha=this.blendSrcAlpha),this.blendDstAlpha!==null&&(n.blendDstAlpha=this.blendDstAlpha),this.blendEquationAlpha!==null&&(n.blendEquationAlpha=this.blendEquationAlpha),this.blendColor&&this.blendColor.isColor&&(n.blendColor=this.blendColor.getHex()),this.blendAlpha!==0&&(n.blendAlpha=this.blendAlpha),this.depthFunc!==js&&(n.depthFunc=this.depthFunc),this.depthTest===!1&&(n.depthTest=this.depthTest),this.depthWrite===!1&&(n.depthWrite=this.depthWrite),this.colorWrite===!1&&(n.colorWrite=this.colorWrite),this.stencilWriteMask!==255&&(n.stencilWriteMask=this.stencilWriteMask),this.stencilFunc!==wl&&(n.stencilFunc=this.stencilFunc),this.stencilRef!==0&&(n.stencilRef=this.stencilRef),this.stencilFuncMask!==255&&(n.stencilFuncMask=this.stencilFuncMask),this.stencilFail!==ui&&(n.stencilFail=this.stencilFail),this.stencilZFail!==ui&&(n.stencilZFail=this.stencilZFail),this.stencilZPass!==ui&&(n.stencilZPass=this.stencilZPass),this.stencilWrite===!0&&(n.stencilWrite=this.stencilWrite),this.rotation!==void 0&&this.rotation!==0&&(n.rotation=this.rotation),this.polygonOffset===!0&&(n.polygonOffset=!0),this.polygonOffsetFactor!==0&&(n.polygonOffsetFactor=this.polygonOffsetFactor),this.polygonOffsetUnits!==0&&(n.polygonOffsetUnits=this.polygonOffsetUnits),this.linewidth!==void 0&&this.linewidth!==1&&(n.linewidth=this.linewidth),this.dashSize!==void 0&&(n.dashSize=this.dashSize),this.gapSize!==void 0&&(n.gapSize=this.gapSize),this.scale!==void 0&&(n.scale=this.scale),this.dithering===!0&&(n.dithering=!0),this.alphaTest>0&&(n.alphaTest=this.alphaTest),this.alphaHash===!0&&(n.alphaHash=!0),this.alphaToCoverage===!0&&(n.alphaToCoverage=!0),this.premultipliedAlpha===!0&&(n.premultipliedAlpha=!0),this.forceSinglePass===!0&&(n.forceSinglePass=!0),this.wireframe===!0&&(n.wireframe=!0),this.wireframeLinewidth>1&&(n.wireframeLinewidth=this.wireframeLinewidth),this.wireframeLinecap!=="round"&&(n.wireframeLinecap=this.wireframeLinecap),this.wireframeLinejoin!=="round"&&(n.wireframeLinejoin=this.wireframeLinejoin),this.flatShading===!0&&(n.flatShading=!0),this.visible===!1&&(n.visible=!1),this.toneMapped===!1&&(n.toneMapped=!1),this.fog===!1&&(n.fog=!1),Object.keys(this.userData).length>0&&(n.userData=this.userData);function s(r){let a=[];for(let o in r){let l=r[o];delete l.metadata,a.push(l)}return a}if(t){let r=s(e.textures),a=s(e.images);r.length>0&&(n.textures=r),a.length>0&&(n.images=a)}return n}clone(){return new this.constructor().copy(this)}copy(e){this.name=e.name,this.blending=e.blending,this.side=e.side,this.vertexColors=e.vertexColors,this.opacity=e.opacity,this.transparent=e.transparent,this.blendSrc=e.blendSrc,this.blendDst=e.blendDst,this.blendEquation=e.blendEquation,this.blendSrcAlpha=e.blendSrcAlpha,this.blendDstAlpha=e.blendDstAlpha,this.blendEquationAlpha=e.blendEquationAlpha,this.blendColor.copy(e.blendColor),this.blendAlpha=e.blendAlpha,this.depthFunc=e.depthFunc,this.depthTest=e.depthTest,this.depthWrite=e.depthWrite,this.stencilWriteMask=e.stencilWriteMask,this.stencilFunc=e.stencilFunc,this.stencilRef=e.stencilRef,this.stencilFuncMask=e.stencilFuncMask,this.stencilFail=e.stencilFail,this.stencilZFail=e.stencilZFail,this.stencilZPass=e.stencilZPass,this.stencilWrite=e.stencilWrite;let t=e.clippingPlanes,n=null;if(t!==null){let s=t.length;n=new Array(s);for(let r=0;r!==s;++r)n[r]=t[r].clone()}return this.clippingPlanes=n,this.clipIntersection=e.clipIntersection,this.clipShadows=e.clipShadows,this.shadowSide=e.shadowSide,this.colorWrite=e.colorWrite,this.precision=e.precision,this.polygonOffset=e.polygonOffset,this.polygonOffsetFactor=e.polygonOffsetFactor,this.polygonOffsetUnits=e.polygonOffsetUnits,this.dithering=e.dithering,this.alphaTest=e.alphaTest,this.alphaHash=e.alphaHash,this.alphaToCoverage=e.alphaToCoverage,this.premultipliedAlpha=e.premultipliedAlpha,this.forceSinglePass=e.forceSinglePass,this.visible=e.visible,this.toneMapped=e.toneMapped,this.userData=JSON.parse(JSON.stringify(e.userData)),this}dispose(){this.dispatchEvent({type:"dispose"})}set needsUpdate(e){e===!0&&this.version++}},Ht=class extends Un{constructor(e){super(),this.isMeshBasicMaterial=!0,this.type="MeshBasicMaterial",this.color=new Ge(16777215),this.map=null,this.lightMap=null,this.lightMapIntensity=1,this.aoMap=null,this.aoMapIntensity=1,this.specularMap=null,this.alphaMap=null,this.envMap=null,this.combine=ao,this.reflectivity=1,this.refractionRatio=.98,this.wireframe=!1,this.wireframeLinewidth=1,this.wireframeLinecap="round",this.wireframeLinejoin="round",this.fog=!0,this.setValues(e)}copy(e){return super.copy(e),this.color.copy(e.color),this.map=e.map,this.lightMap=e.lightMap,this.lightMapIntensity=e.lightMapIntensity,this.aoMap=e.aoMap,this.aoMapIntensity=e.aoMapIntensity,this.specularMap=e.specularMap,this.alphaMap=e.alphaMap,this.envMap=e.envMap,this.combine=e.combine,this.reflectivity=e.reflectivity,this.refractionRatio=e.refractionRatio,this.wireframe=e.wireframe,this.wireframeLinewidth=e.wireframeLinewidth,this.wireframeLinecap=e.wireframeLinecap,this.wireframeLinejoin=e.wireframeLinejoin,this.fog=e.fog,this}};var ct=new L,Is=new we,st=class{constructor(e,t,n=!1){if(Array.isArray(e))throw new TypeError("THREE.BufferAttribute: array should be a Typed Array.");this.isBufferAttribute=!0,this.name="",this.array=e,this.itemSize=t,this.count=e!==void 0?e.length/t:0,this.normalized=n,this.usage=Tl,this._updateRange={offset:0,count:-1},this.updateRanges=[],this.gpuType=Ln,this.version=0}onUploadCallback(){}set needsUpdate(e){e===!0&&this.version++}get updateRange(){return console.warn("THREE.BufferAttribute: updateRange() is deprecated and will be removed in r169. Use addUpdateRange() instead."),this._updateRange}setUsage(e){return this.usage=e,this}addUpdateRange(e,t){this.updateRanges.push({start:e,count:t})}clearUpdateRanges(){this.updateRanges.length=0}copy(e){return this.name=e.name,this.array=new e.array.constructor(e.array),this.itemSize=e.itemSize,this.count=e.count,this.normalized=e.normalized,this.usage=e.usage,this.gpuType=e.gpuType,this}copyAt(e,t,n){e*=this.itemSize,n*=t.itemSize;for(let s=0,r=this.itemSize;s<r;s++)this.array[e+s]=t.array[n+s];return this}copyArray(e){return this.array.set(e),this}applyMatrix3(e){if(this.itemSize===2)for(let t=0,n=this.count;t<n;t++)Is.fromBufferAttribute(this,t),Is.applyMatrix3(e),this.setXY(t,Is.x,Is.y);else if(this.itemSize===3)for(let t=0,n=this.count;t<n;t++)ct.fromBufferAttribute(this,t),ct.applyMatrix3(e),this.setXYZ(t,ct.x,ct.y,ct.z);return this}applyMatrix4(e){for(let t=0,n=this.count;t<n;t++)ct.fromBufferAttribute(this,t),ct.applyMatrix4(e),this.setXYZ(t,ct.x,ct.y,ct.z);return this}applyNormalMatrix(e){for(let t=0,n=this.count;t<n;t++)ct.fromBufferAttribute(this,t),ct.applyNormalMatrix(e),this.setXYZ(t,ct.x,ct.y,ct.z);return this}transformDirection(e){for(let t=0,n=this.count;t<n;t++)ct.fromBufferAttribute(this,t),ct.transformDirection(e),this.setXYZ(t,ct.x,ct.y,ct.z);return this}set(e,t=0){return this.array.set(e,t),this}getComponent(e,t){let n=this.array[e*this.itemSize+t];return this.normalized&&(n=Ti(n,this.array)),n}setComponent(e,t,n){return this.normalized&&(n=Bt(n,this.array)),this.array[e*this.itemSize+t]=n,this}getX(e){let t=this.array[e*this.itemSize];return this.normalized&&(t=Ti(t,this.array)),t}setX(e,t){return this.normalized&&(t=Bt(t,this.array)),this.array[e*this.itemSize]=t,this}getY(e){let t=this.array[e*this.itemSize+1];return this.normalized&&(t=Ti(t,this.array)),t}setY(e,t){return this.normalized&&(t=Bt(t,this.array)),this.array[e*this.itemSize+1]=t,this}getZ(e){let t=this.array[e*this.itemSize+2];return this.normalized&&(t=Ti(t,this.array)),t}setZ(e,t){return this.normalized&&(t=Bt(t,this.array)),this.array[e*this.itemSize+2]=t,this}getW(e){let t=this.array[e*this.itemSize+3];return this.normalized&&(t=Ti(t,this.array)),t}setW(e,t){return this.normalized&&(t=Bt(t,this.array)),this.array[e*this.itemSize+3]=t,this}setXY(e,t,n){return e*=this.itemSize,this.normalized&&(t=Bt(t,this.array),n=Bt(n,this.array)),this.array[e+0]=t,this.array[e+1]=n,this}setXYZ(e,t,n,s){return e*=this.itemSize,this.normalized&&(t=Bt(t,this.array),n=Bt(n,this.array),s=Bt(s,this.array)),this.array[e+0]=t,this.array[e+1]=n,this.array[e+2]=s,this}setXYZW(e,t,n,s,r){return e*=this.itemSize,this.normalized&&(t=Bt(t,this.array),n=Bt(n,this.array),s=Bt(s,this.array),r=Bt(r,this.array)),this.array[e+0]=t,this.array[e+1]=n,this.array[e+2]=s,this.array[e+3]=r,this}onUpload(e){return this.onUploadCallback=e,this}clone(){return new this.constructor(this.array,this.itemSize).copy(this)}toJSON(){let e={itemSize:this.itemSize,type:this.array.constructor.name,array:Array.from(this.array),normalized:this.normalized};return this.name!==""&&(e.name=this.name),this.usage!==Tl&&(e.usage=this.usage),e}};var rs=class extends st{constructor(e,t,n){super(new Uint16Array(e),t,n)}};var or=class extends st{constructor(e,t,n){super(new Uint32Array(e),t,n)}};var qt=class extends st{constructor(e,t,n){super(new Float32Array(e),t,n)}};var Hh=0,$t=new Ke,pa=new Pt,bi=new L,Wt=new vn,ji=new vn,xt=new L,At=class i extends un{constructor(){super(),this.isBufferGeometry=!0,Object.defineProperty(this,"id",{value:Hh++}),this.uuid=zi(),this.name="",this.type="BufferGeometry",this.index=null,this.attributes={},this.morphAttributes={},this.morphTargetsRelative=!1,this.groups=[],this.boundingBox=null,this.boundingSphere=null,this.drawRange={start:0,count:1/0},this.userData={}}getIndex(){return this.index}setIndex(e){return Array.isArray(e)?this.index=new(Fd(e)?or:rs)(e,1):this.index=e,this}getAttribute(e){return this.attributes[e]}setAttribute(e,t){return this.attributes[e]=t,this}deleteAttribute(e){return delete this.attributes[e],this}hasAttribute(e){return this.attributes[e]!==void 0}addGroup(e,t,n=0){this.groups.push({start:e,count:t,materialIndex:n})}clearGroups(){this.groups=[]}setDrawRange(e,t){this.drawRange.start=e,this.drawRange.count=t}applyMatrix4(e){let t=this.attributes.position;t!==void 0&&(t.applyMatrix4(e),t.needsUpdate=!0);let n=this.attributes.normal;if(n!==void 0){let r=new Oe().getNormalMatrix(e);n.applyNormalMatrix(r),n.needsUpdate=!0}let s=this.attributes.tangent;return s!==void 0&&(s.transformDirection(e),s.needsUpdate=!0),this.boundingBox!==null&&this.computeBoundingBox(),this.boundingSphere!==null&&this.computeBoundingSphere(),this}applyQuaternion(e){return $t.makeRotationFromQuaternion(e),this.applyMatrix4($t),this}rotateX(e){return $t.makeRotationX(e),this.applyMatrix4($t),this}rotateY(e){return $t.makeRotationY(e),this.applyMatrix4($t),this}rotateZ(e){return $t.makeRotationZ(e),this.applyMatrix4($t),this}translate(e,t,n){return $t.makeTranslation(e,t,n),this.applyMatrix4($t),this}scale(e,t,n){return $t.makeScale(e,t,n),this.applyMatrix4($t),this}lookAt(e){return pa.lookAt(e),pa.updateMatrix(),this.applyMatrix4(pa.matrix),this}center(){return this.computeBoundingBox(),this.boundingBox.getCenter(bi).negate(),this.translate(bi.x,bi.y,bi.z),this}setFromPoints(e){let t=[];for(let n=0,s=e.length;n<s;n++){let r=e[n];t.push(r.x,r.y,r.z||0)}return this.setAttribute("position",new qt(t,3)),this}computeBoundingBox(){this.boundingBox===null&&(this.boundingBox=new vn);let e=this.attributes.position,t=this.morphAttributes.position;if(e&&e.isGLBufferAttribute){console.error('THREE.BufferGeometry.computeBoundingBox(): GLBufferAttribute requires a manual bounding box. Alternatively set "mesh.frustumCulled" to "false".',this),this.boundingBox.set(new L(-1/0,-1/0,-1/0),new L(1/0,1/0,1/0));return}if(e!==void 0){if(this.boundingBox.setFromBufferAttribute(e),t)for(let n=0,s=t.length;n<s;n++){let r=t[n];Wt.setFromBufferAttribute(r),this.morphTargetsRelative?(xt.addVectors(this.boundingBox.min,Wt.min),this.boundingBox.expandByPoint(xt),xt.addVectors(this.boundingBox.max,Wt.max),this.boundingBox.expandByPoint(xt)):(this.boundingBox.expandByPoint(Wt.min),this.boundingBox.expandByPoint(Wt.max))}}else this.boundingBox.makeEmpty();(isNaN(this.boundingBox.min.x)||isNaN(this.boundingBox.min.y)||isNaN(this.boundingBox.min.z))&&console.error('THREE.BufferGeometry.computeBoundingBox(): Computed min/max have NaN values. The "position" attribute is likely to have NaN values.',this)}computeBoundingSphere(){this.boundingSphere===null&&(this.boundingSphere=new _n);let e=this.attributes.position,t=this.morphAttributes.position;if(e&&e.isGLBufferAttribute){console.error('THREE.BufferGeometry.computeBoundingSphere(): GLBufferAttribute requires a manual bounding sphere. Alternatively set "mesh.frustumCulled" to "false".',this),this.boundingSphere.set(new L,1/0);return}if(e){let n=this.boundingSphere.center;if(Wt.setFromBufferAttribute(e),t)for(let r=0,a=t.length;r<a;r++){let o=t[r];ji.setFromBufferAttribute(o),this.morphTargetsRelative?(xt.addVectors(Wt.min,ji.min),Wt.expandByPoint(xt),xt.addVectors(Wt.max,ji.max),Wt.expandByPoint(xt)):(Wt.expandByPoint(ji.min),Wt.expandByPoint(ji.max))}Wt.getCenter(n);let s=0;for(let r=0,a=e.count;r<a;r++)xt.fromBufferAttribute(e,r),s=Math.max(s,n.distanceToSquared(xt));if(t)for(let r=0,a=t.length;r<a;r++){let o=t[r],l=this.morphTargetsRelative;for(let d=0,c=o.count;d<c;d++)xt.fromBufferAttribute(o,d),l&&(bi.fromBufferAttribute(e,d),xt.add(bi)),s=Math.max(s,n.distanceToSquared(xt))}this.boundingSphere.radius=Math.sqrt(s),isNaN(this.boundingSphere.radius)&&console.error('THREE.BufferGeometry.computeBoundingSphere(): Computed radius is NaN. The "position" attribute is likely to have NaN values.',this)}}computeTangents(){let e=this.index,t=this.attributes;if(e===null||t.position===void 0||t.normal===void 0||t.uv===void 0){console.error("THREE.BufferGeometry: .computeTangents() failed. Missing required attributes (index, position, normal or uv)");return}let n=e.array,s=t.position.array,r=t.normal.array,a=t.uv.array,o=s.length/3;this.hasAttribute("tangent")===!1&&this.setAttribute("tangent",new st(new Float32Array(4*o),4));let l=this.getAttribute("tangent").array,d=[],c=[];for(let v=0;v<o;v++)d[v]=new L,c[v]=new L;let h=new L,u=new L,p=new L,x=new we,g=new we,m=new we,f=new L,_=new L;function y(v,k,W){h.fromArray(s,v*3),u.fromArray(s,k*3),p.fromArray(s,W*3),x.fromArray(a,v*2),g.fromArray(a,k*2),m.fromArray(a,W*2),u.sub(h),p.sub(h),g.sub(x),m.sub(x);let ie=1/(g.x*m.y-m.x*g.y);isFinite(ie)&&(f.copy(u).multiplyScalar(m.y).addScaledVector(p,-g.y).multiplyScalar(ie),_.copy(p).multiplyScalar(g.x).addScaledVector(u,-m.x).multiplyScalar(ie),d[v].add(f),d[k].add(f),d[W].add(f),c[v].add(_),c[k].add(_),c[W].add(_))}let M=this.groups;M.length===0&&(M=[{start:0,count:n.length}]);for(let v=0,k=M.length;v<k;++v){let W=M[v],ie=W.start,D=W.count;for(let P=ie,V=ie+D;P<V;P+=3)y(n[P+0],n[P+1],n[P+2])}let B=new L,T=new L,A=new L,H=new L;function b(v){A.fromArray(r,v*3),H.copy(A);let k=d[v];B.copy(k),B.sub(A.multiplyScalar(A.dot(k))).normalize(),T.crossVectors(H,k);let ie=T.dot(c[v])<0?-1:1;l[v*4]=B.x,l[v*4+1]=B.y,l[v*4+2]=B.z,l[v*4+3]=ie}for(let v=0,k=M.length;v<k;++v){let W=M[v],ie=W.start,D=W.count;for(let P=ie,V=ie+D;P<V;P+=3)b(n[P+0]),b(n[P+1]),b(n[P+2])}}computeVertexNormals(){let e=this.index,t=this.getAttribute("position");if(t!==void 0){let n=this.getAttribute("normal");if(n===void 0)n=new st(new Float32Array(t.count*3),3),this.setAttribute("normal",n);else for(let u=0,p=n.count;u<p;u++)n.setXYZ(u,0,0,0);let s=new L,r=new L,a=new L,o=new L,l=new L,d=new L,c=new L,h=new L;if(e)for(let u=0,p=e.count;u<p;u+=3){let x=e.getX(u+0),g=e.getX(u+1),m=e.getX(u+2);s.fromBufferAttribute(t,x),r.fromBufferAttribute(t,g),a.fromBufferAttribute(t,m),c.subVectors(a,r),h.subVectors(s,r),c.cross(h),o.fromBufferAttribute(n,x),l.fromBufferAttribute(n,g),d.fromBufferAttribute(n,m),o.add(c),l.add(c),d.add(c),n.setXYZ(x,o.x,o.y,o.z),n.setXYZ(g,l.x,l.y,l.z),n.setXYZ(m,d.x,d.y,d.z)}else for(let u=0,p=t.count;u<p;u+=3)s.fromBufferAttribute(t,u+0),r.fromBufferAttribute(t,u+1),a.fromBufferAttribute(t,u+2),c.subVectors(a,r),h.subVectors(s,r),c.cross(h),n.setXYZ(u+0,c.x,c.y,c.z),n.setXYZ(u+1,c.x,c.y,c.z),n.setXYZ(u+2,c.x,c.y,c.z);this.normalizeNormals(),n.needsUpdate=!0}}normalizeNormals(){let e=this.attributes.normal;for(let t=0,n=e.count;t<n;t++)xt.fromBufferAttribute(e,t),xt.normalize(),e.setXYZ(t,xt.x,xt.y,xt.z)}toNonIndexed(){function e(o,l){let d=o.array,c=o.itemSize,h=o.normalized,u=new d.constructor(l.length*c),p=0,x=0;for(let g=0,m=l.length;g<m;g++){o.isInterleavedBufferAttribute?p=l[g]*o.data.stride+o.offset:p=l[g]*c;for(let f=0;f<c;f++)u[x++]=d[p++]}return new st(u,c,h)}if(this.index===null)return console.warn("THREE.BufferGeometry.toNonIndexed(): BufferGeometry is already non-indexed."),this;let t=new i,n=this.index.array,s=this.attributes;for(let o in s){let l=s[o],d=e(l,n);t.setAttribute(o,d)}let r=this.morphAttributes;for(let o in r){let l=[],d=r[o];for(let c=0,h=d.length;c<h;c++){let u=d[c],p=e(u,n);l.push(p)}t.morphAttributes[o]=l}t.morphTargetsRelative=this.morphTargetsRelative;let a=this.groups;for(let o=0,l=a.length;o<l;o++){let d=a[o];t.addGroup(d.start,d.count,d.materialIndex)}return t}toJSON(){let e={metadata:{version:4.6,type:"BufferGeometry",generator:"BufferGeometry.toJSON"}};if(e.uuid=this.uuid,e.type=this.type,this.name!==""&&(e.name=this.name),Object.keys(this.userData).length>0&&(e.userData=this.userData),this.parameters!==void 0){let l=this.parameters;for(let d in l)l[d]!==void 0&&(e[d]=l[d]);return e}e.data={attributes:{}};let t=this.index;t!==null&&(e.data.index={type:t.array.constructor.name,array:Array.prototype.slice.call(t.array)});let n=this.attributes;for(let l in n){let d=n[l];e.data.attributes[l]=d.toJSON(e.data)}let s={},r=!1;for(let l in this.morphAttributes){let d=this.morphAttributes[l],c=[];for(let h=0,u=d.length;h<u;h++){let p=d[h];c.push(p.toJSON(e.data))}c.length>0&&(s[l]=c,r=!0)}r&&(e.data.morphAttributes=s,e.data.morphTargetsRelative=this.morphTargetsRelative);let a=this.groups;a.length>0&&(e.data.groups=JSON.parse(JSON.stringify(a)));let o=this.boundingSphere;return o!==null&&(e.data.boundingSphere={center:o.center.toArray(),radius:o.radius}),e}clone(){return new this.constructor().copy(this)}copy(e){this.index=null,this.attributes={},this.morphAttributes={},this.groups=[],this.boundingBox=null,this.boundingSphere=null;let t={};this.name=e.name;let n=e.index;n!==null&&this.setIndex(n.clone(t));let s=e.attributes;for(let d in s){let c=s[d];this.setAttribute(d,c.clone(t))}let r=e.morphAttributes;for(let d in r){let c=[],h=r[d];for(let u=0,p=h.length;u<p;u++)c.push(h[u].clone(t));this.morphAttributes[d]=c}this.morphTargetsRelative=e.morphTargetsRelative;let a=e.groups;for(let d=0,c=a.length;d<c;d++){let h=a[d];this.addGroup(h.start,h.count,h.materialIndex)}let o=e.boundingBox;o!==null&&(this.boundingBox=o.clone());let l=e.boundingSphere;return l!==null&&(this.boundingSphere=l.clone()),this.drawRange.start=e.drawRange.start,this.drawRange.count=e.drawRange.count,this.userData=e.userData,this}dispose(){this.dispatchEvent({type:"dispose"})}},zl=new Ke,Wn=new Qn,Ps=new _n,Vl=new L,Ci=new L,Ei=new L,vi=new L,fa=new L,Fs=new L,Ns=new we,Us=new we,Os=new we,Wl=new L,ql=new L,Xl=new L,ks=new L,Hs=new L,tt=class extends Pt{constructor(e=new At,t=new Ht){super(),this.isMesh=!0,this.type="Mesh",this.geometry=e,this.material=t,this.updateMorphTargets()}copy(e,t){return super.copy(e,t),e.morphTargetInfluences!==void 0&&(this.morphTargetInfluences=e.morphTargetInfluences.slice()),e.morphTargetDictionary!==void 0&&(this.morphTargetDictionary=Object.assign({},e.morphTargetDictionary)),this.material=Array.isArray(e.material)?e.material.slice():e.material,this.geometry=e.geometry,this}updateMorphTargets(){let t=this.geometry.morphAttributes,n=Object.keys(t);if(n.length>0){let s=t[n[0]];if(s!==void 0){this.morphTargetInfluences=[],this.morphTargetDictionary={};for(let r=0,a=s.length;r<a;r++){let o=s[r].name||String(r);this.morphTargetInfluences.push(0),this.morphTargetDictionary[o]=r}}}}getVertexPosition(e,t){let n=this.geometry,s=n.attributes.position,r=n.morphAttributes.position,a=n.morphTargetsRelative;t.fromBufferAttribute(s,e);let o=this.morphTargetInfluences;if(r&&o){Fs.set(0,0,0);for(let l=0,d=r.length;l<d;l++){let c=o[l],h=r[l];c!==0&&(fa.fromBufferAttribute(h,e),a?Fs.addScaledVector(fa,c):Fs.addScaledVector(fa.sub(t),c))}t.add(Fs)}return t}raycast(e,t){let n=this.geometry,s=this.material,r=this.matrixWorld;s!==void 0&&(n.boundingSphere===null&&n.computeBoundingSphere(),Ps.copy(n.boundingSphere),Ps.applyMatrix4(r),Wn.copy(e.ray).recast(e.near),!(Ps.containsPoint(Wn.origin)===!1&&(Wn.intersectSphere(Ps,Vl)===null||Wn.origin.distanceToSquared(Vl)>(e.far-e.near)**2))&&(zl.copy(r).invert(),Wn.copy(e.ray).applyMatrix4(zl),!(n.boundingBox!==null&&Wn.intersectsBox(n.boundingBox)===!1)&&this._computeIntersections(e,t,Wn)))}_computeIntersections(e,t,n){let s,r=this.geometry,a=this.material,o=r.index,l=r.attributes.position,d=r.attributes.uv,c=r.attributes.uv1,h=r.attributes.normal,u=r.groups,p=r.drawRange;if(o!==null)if(Array.isArray(a))for(let x=0,g=u.length;x<g;x++){let m=u[x],f=a[m.materialIndex],_=Math.max(m.start,p.start),y=Math.min(o.count,Math.min(m.start+m.count,p.start+p.count));for(let M=_,B=y;M<B;M+=3){let T=o.getX(M),A=o.getX(M+1),H=o.getX(M+2);s=Gs(this,f,e,n,d,c,h,T,A,H),s&&(s.faceIndex=Math.floor(M/3),s.face.materialIndex=m.materialIndex,t.push(s))}}else{let x=Math.max(0,p.start),g=Math.min(o.count,p.start+p.count);for(let m=x,f=g;m<f;m+=3){let _=o.getX(m),y=o.getX(m+1),M=o.getX(m+2);s=Gs(this,a,e,n,d,c,h,_,y,M),s&&(s.faceIndex=Math.floor(m/3),t.push(s))}}else if(l!==void 0)if(Array.isArray(a))for(let x=0,g=u.length;x<g;x++){let m=u[x],f=a[m.materialIndex],_=Math.max(m.start,p.start),y=Math.min(l.count,Math.min(m.start+m.count,p.start+p.count));for(let M=_,B=y;M<B;M+=3){let T=M,A=M+1,H=M+2;s=Gs(this,f,e,n,d,c,h,T,A,H),s&&(s.faceIndex=Math.floor(M/3),s.face.materialIndex=m.materialIndex,t.push(s))}}else{let x=Math.max(0,p.start),g=Math.min(l.count,p.start+p.count);for(let m=x,f=g;m<f;m+=3){let _=m,y=m+1,M=m+2;s=Gs(this,a,e,n,d,c,h,_,y,M),s&&(s.faceIndex=Math.floor(m/3),t.push(s))}}}};function Gh(i,e,t,n,s,r,a,o){let l;if(e.side===kt?l=n.intersectTriangle(a,r,s,!0,o):l=n.intersectTriangle(s,r,a,e.side===Fn,o),l===null)return null;Hs.copy(o),Hs.applyMatrix4(i.matrixWorld);let d=t.ray.origin.distanceTo(Hs);return d<t.near||d>t.far?null:{distance:d,point:Hs.clone(),object:i}}function Gs(i,e,t,n,s,r,a,o,l,d){i.getVertexPosition(o,Ci),i.getVertexPosition(l,Ei),i.getVertexPosition(d,vi);let c=Gh(i,e,t,n,Ci,Ei,vi,ks);if(c){s&&(Ns.fromBufferAttribute(s,o),Us.fromBufferAttribute(s,l),Os.fromBufferAttribute(s,d),c.uv=Ri.getInterpolation(ks,Ci,Ei,vi,Ns,Us,Os,new we)),r&&(Ns.fromBufferAttribute(r,o),Us.fromBufferAttribute(r,l),Os.fromBufferAttribute(r,d),c.uv1=Ri.getInterpolation(ks,Ci,Ei,vi,Ns,Us,Os,new we),c.uv2=c.uv1),a&&(Wl.fromBufferAttribute(a,o),ql.fromBufferAttribute(a,l),Xl.fromBufferAttribute(a,d),c.normal=Ri.getInterpolation(ks,Ci,Ei,vi,Wl,ql,Xl,new L),c.normal.dot(n.direction)>0&&c.normal.multiplyScalar(-1));let h={a:o,b:l,c:d,normal:new L,materialIndex:0};Ri.getNormal(Ci,Ei,vi,h.normal),c.face=h}return c}var hn=class i extends At{constructor(e=1,t=1,n=1,s=1,r=1,a=1){super(),this.type="BoxGeometry",this.parameters={width:e,height:t,depth:n,widthSegments:s,heightSegments:r,depthSegments:a};let o=this;s=Math.floor(s),r=Math.floor(r),a=Math.floor(a);let l=[],d=[],c=[],h=[],u=0,p=0;x("z","y","x",-1,-1,n,t,e,a,r,0),x("z","y","x",1,-1,n,t,-e,a,r,1),x("x","z","y",1,1,e,n,t,s,a,2),x("x","z","y",1,-1,e,n,-t,s,a,3),x("x","y","z",1,-1,e,t,n,s,r,4),x("x","y","z",-1,-1,e,t,-n,s,r,5),this.setIndex(l),this.setAttribute("position",new qt(d,3)),this.setAttribute("normal",new qt(c,3)),this.setAttribute("uv",new qt(h,2));function x(g,m,f,_,y,M,B,T,A,H,b){let v=M/A,k=B/H,W=M/2,ie=B/2,D=T/2,P=A+1,V=H+1,Y=0,X=0,q=new L;for(let Z=0;Z<V;Z++){let te=Z*k-ie;for(let he=0;he<P;he++){let z=he*v-W;q[g]=z*_,q[m]=te*y,q[f]=D,d.push(q.x,q.y,q.z),q[g]=0,q[m]=0,q[f]=T>0?1:-1,c.push(q.x,q.y,q.z),h.push(he/A),h.push(1-Z/H),Y+=1}}for(let Z=0;Z<H;Z++)for(let te=0;te<A;te++){let he=u+te+P*Z,z=u+te+P*(Z+1),j=u+(te+1)+P*(Z+1),ue=u+(te+1)+P*Z;l.push(he,z,ue),l.push(z,j,ue),X+=6}o.addGroup(p,X,b),p+=X,u+=Y}}copy(e){return super.copy(e),this.parameters=Object.assign({},e.parameters),this}static fromJSON(e){return new i(e.width,e.height,e.depth,e.widthSegments,e.heightSegments,e.depthSegments)}};function ki(i){let e={};for(let t in i){e[t]={};for(let n in i[t]){let s=i[t][n];s&&(s.isColor||s.isMatrix3||s.isMatrix4||s.isVector2||s.isVector3||s.isVector4||s.isTexture||s.isQuaternion)?s.isRenderTargetTexture?(console.warn("UniformsUtils: Textures of render targets cannot be cloned via cloneUniforms() or mergeUniforms()."),e[t][n]=null):e[t][n]=s.clone():Array.isArray(s)?e[t][n]=s.slice():e[t][n]=s}}return e}function Dt(i){let e={};for(let t=0;t<i.length;t++){let n=ki(i[t]);for(let s in n)e[s]=n[s]}return e}function zh(i){let e=[];for(let t=0;t<i.length;t++)e.push(i[t].clone());return e}function Ud(i){return i.getRenderTarget()===null?i.outputColorSpace:je.workingColorSpace}var Vh={clone:ki,merge:Dt},Wh=`void main() {
	gl_Position = projectionMatrix * modelViewMatrix * vec4( position, 1.0 );
}`,qh=`void main() {
	gl_FragColor = vec4( 1.0, 0.0, 0.0, 1.0 );
}`,an=class extends Un{constructor(e){super(),this.isShaderMaterial=!0,this.type="ShaderMaterial",this.defines={},this.uniforms={},this.uniformsGroups=[],this.vertexShader=Wh,this.fragmentShader=qh,this.linewidth=1,this.wireframe=!1,this.wireframeLinewidth=1,this.fog=!1,this.lights=!1,this.clipping=!1,this.forceSinglePass=!0,this.extensions={derivatives:!1,fragDepth:!1,drawBuffers:!1,shaderTextureLOD:!1,clipCullDistance:!1},this.defaultAttributeValues={color:[1,1,1],uv:[0,0],uv1:[0,0]},this.index0AttributeName=void 0,this.uniformsNeedUpdate=!1,this.glslVersion=null,e!==void 0&&this.setValues(e)}copy(e){return super.copy(e),this.fragmentShader=e.fragmentShader,this.vertexShader=e.vertexShader,this.uniforms=ki(e.uniforms),this.uniformsGroups=zh(e.uniformsGroups),this.defines=Object.assign({},e.defines),this.wireframe=e.wireframe,this.wireframeLinewidth=e.wireframeLinewidth,this.fog=e.fog,this.lights=e.lights,this.clipping=e.clipping,this.extensions=Object.assign({},e.extensions),this.glslVersion=e.glslVersion,this}toJSON(e){let t=super.toJSON(e);t.glslVersion=this.glslVersion,t.uniforms={};for(let s in this.uniforms){let a=this.uniforms[s].value;a&&a.isTexture?t.uniforms[s]={type:"t",value:a.toJSON(e).uuid}:a&&a.isColor?t.uniforms[s]={type:"c",value:a.getHex()}:a&&a.isVector2?t.uniforms[s]={type:"v2",value:a.toArray()}:a&&a.isVector3?t.uniforms[s]={type:"v3",value:a.toArray()}:a&&a.isVector4?t.uniforms[s]={type:"v4",value:a.toArray()}:a&&a.isMatrix3?t.uniforms[s]={type:"m3",value:a.toArray()}:a&&a.isMatrix4?t.uniforms[s]={type:"m4",value:a.toArray()}:t.uniforms[s]={value:a}}Object.keys(this.defines).length>0&&(t.defines=this.defines),t.vertexShader=this.vertexShader,t.fragmentShader=this.fragmentShader,t.lights=this.lights,t.clipping=this.clipping;let n={};for(let s in this.extensions)this.extensions[s]===!0&&(n[s]=!0);return Object.keys(n).length>0&&(t.extensions=n),t}},lr=class extends Pt{constructor(){super(),this.isCamera=!0,this.type="Camera",this.matrixWorldInverse=new Ke,this.projectionMatrix=new Ke,this.projectionMatrixInverse=new Ke,this.coordinateSystem=En}copy(e,t){return super.copy(e,t),this.matrixWorldInverse.copy(e.matrixWorldInverse),this.projectionMatrix.copy(e.projectionMatrix),this.projectionMatrixInverse.copy(e.projectionMatrixInverse),this.coordinateSystem=e.coordinateSystem,this}getWorldDirection(e){return super.getWorldDirection(e).negate()}updateMatrixWorld(e){super.updateMatrixWorld(e),this.matrixWorldInverse.copy(this.matrixWorld).invert()}updateWorldMatrix(e,t){super.updateWorldMatrix(e,t),this.matrixWorldInverse.copy(this.matrixWorld).invert()}clone(){return new this.constructor().copy(this)}},Lt=class extends lr{constructor(e=50,t=1,n=.1,s=2e3){super(),this.isPerspectiveCamera=!0,this.type="PerspectiveCamera",this.fov=e,this.zoom=1,this.near=n,this.far=s,this.focus=10,this.aspect=t,this.view=null,this.filmGauge=35,this.filmOffset=0,this.updateProjectionMatrix()}copy(e,t){return super.copy(e,t),this.fov=e.fov,this.zoom=e.zoom,this.near=e.near,this.far=e.far,this.focus=e.focus,this.aspect=e.aspect,this.view=e.view===null?null:Object.assign({},e.view),this.filmGauge=e.filmGauge,this.filmOffset=e.filmOffset,this}setFocalLength(e){let t=.5*this.getFilmHeight()/e;this.fov=is*2*Math.atan(t),this.updateProjectionMatrix()}getFocalLength(){let e=Math.tan(Zi*.5*this.fov);return .5*this.getFilmHeight()/e}getEffectiveFOV(){return is*2*Math.atan(Math.tan(Zi*.5*this.fov)/this.zoom)}getFilmWidth(){return this.filmGauge*Math.min(this.aspect,1)}getFilmHeight(){return this.filmGauge/Math.max(this.aspect,1)}setViewOffset(e,t,n,s,r,a){this.aspect=e/t,this.view===null&&(this.view={enabled:!0,fullWidth:1,fullHeight:1,offsetX:0,offsetY:0,width:1,height:1}),this.view.enabled=!0,this.view.fullWidth=e,this.view.fullHeight=t,this.view.offsetX=n,this.view.offsetY=s,this.view.width=r,this.view.height=a,this.updateProjectionMatrix()}clearViewOffset(){this.view!==null&&(this.view.enabled=!1),this.updateProjectionMatrix()}updateProjectionMatrix(){let e=this.near,t=e*Math.tan(Zi*.5*this.fov)/this.zoom,n=2*t,s=this.aspect*n,r=-.5*s,a=this.view;if(this.view!==null&&this.view.enabled){let l=a.fullWidth,d=a.fullHeight;r+=a.offsetX*s/l,t-=a.offsetY*n/d,s*=a.width/l,n*=a.height/d}let o=this.filmOffset;o!==0&&(r+=e*o/this.getFilmWidth()),this.projectionMatrix.makePerspective(r,r+s,t,t-n,e,this.far,this.coordinateSystem),this.projectionMatrixInverse.copy(this.projectionMatrix).invert()}toJSON(e){let t=super.toJSON(e);return t.object.fov=this.fov,t.object.zoom=this.zoom,t.object.near=this.near,t.object.far=this.far,t.object.focus=this.focus,t.object.aspect=this.aspect,this.view!==null&&(t.object.view=Object.assign({},this.view)),t.object.filmGauge=this.filmGauge,t.object.filmOffset=this.filmOffset,t}},_i=-90,Mi=1,La=class extends Pt{constructor(e,t,n){super(),this.type="CubeCamera",this.renderTarget=n,this.coordinateSystem=null,this.activeMipmapLevel=0;let s=new Lt(_i,Mi,e,t);s.layers=this.layers,this.add(s);let r=new Lt(_i,Mi,e,t);r.layers=this.layers,this.add(r);let a=new Lt(_i,Mi,e,t);a.layers=this.layers,this.add(a);let o=new Lt(_i,Mi,e,t);o.layers=this.layers,this.add(o);let l=new Lt(_i,Mi,e,t);l.layers=this.layers,this.add(l);let d=new Lt(_i,Mi,e,t);d.layers=this.layers,this.add(d)}updateCoordinateSystem(){let e=this.coordinateSystem,t=this.children.concat(),[n,s,r,a,o,l]=t;for(let d of t)this.remove(d);if(e===En)n.up.set(0,1,0),n.lookAt(1,0,0),s.up.set(0,1,0),s.lookAt(-1,0,0),r.up.set(0,0,-1),r.lookAt(0,1,0),a.up.set(0,0,1),a.lookAt(0,-1,0),o.up.set(0,1,0),o.lookAt(0,0,1),l.up.set(0,1,0),l.lookAt(0,0,-1);else if(e===tr)n.up.set(0,-1,0),n.lookAt(-1,0,0),s.up.set(0,-1,0),s.lookAt(1,0,0),r.up.set(0,0,1),r.lookAt(0,1,0),a.up.set(0,0,-1),a.lookAt(0,-1,0),o.up.set(0,-1,0),o.lookAt(0,0,1),l.up.set(0,-1,0),l.lookAt(0,0,-1);else throw new Error("THREE.CubeCamera.updateCoordinateSystem(): Invalid coordinate system: "+e);for(let d of t)this.add(d),d.updateMatrixWorld()}update(e,t){this.parent===null&&this.updateMatrixWorld();let{renderTarget:n,activeMipmapLevel:s}=this;this.coordinateSystem!==e.coordinateSystem&&(this.coordinateSystem=e.coordinateSystem,this.updateCoordinateSystem());let[r,a,o,l,d,c]=this.children,h=e.getRenderTarget(),u=e.getActiveCubeFace(),p=e.getActiveMipmapLevel(),x=e.xr.enabled;e.xr.enabled=!1;let g=n.texture.generateMipmaps;n.texture.generateMipmaps=!1,e.setRenderTarget(n,0,s),e.render(t,r),e.setRenderTarget(n,1,s),e.render(t,a),e.setRenderTarget(n,2,s),e.render(t,o),e.setRenderTarget(n,3,s),e.render(t,l),e.setRenderTarget(n,4,s),e.render(t,d),n.texture.generateMipmaps=g,e.setRenderTarget(n,5,s),e.render(t,c),e.setRenderTarget(h,u,p),e.xr.enabled=x,n.texture.needsPMREMUpdate=!0}},dr=class extends It{constructor(e,t,n,s,r,a,o,l,d,c){e=e!==void 0?e:[],t=t!==void 0?t:Fi,super(e,t,n,s,r,a,o,l,d,c),this.isCubeTexture=!0,this.flipY=!1}get images(){return this.image}set images(e){this.image=e}},Ia=class extends rn{constructor(e=1,t={}){super(e,e,t),this.isWebGLCubeRenderTarget=!0;let n={width:e,height:e,depth:1},s=[n,n,n,n,n,n];t.encoding!==void 0&&(es("THREE.WebGLCubeRenderTarget: option.encoding has been replaced by option.colorSpace."),t.colorSpace=t.encoding===Jn?bt:jt),this.texture=new dr(s,t.mapping,t.wrapS,t.wrapT,t.magFilter,t.minFilter,t.format,t.type,t.anisotropy,t.colorSpace),this.texture.isRenderTargetTexture=!0,this.texture.generateMipmaps=t.generateMipmaps!==void 0?t.generateMipmaps:!1,this.texture.minFilter=t.minFilter!==void 0?t.minFilter:gt}fromEquirectangularTexture(e,t){this.texture.type=t.type,this.texture.colorSpace=t.colorSpace,this.texture.generateMipmaps=t.generateMipmaps,this.texture.minFilter=t.minFilter,this.texture.magFilter=t.magFilter;let n={uniforms:{tEquirect:{value:null}},vertexShader:`

				varying vec3 vWorldDirection;

				vec3 transformDirection( in vec3 dir, in mat4 matrix ) {

					return normalize( ( matrix * vec4( dir, 0.0 ) ).xyz );

				}

				void main() {

					vWorldDirection = transformDirection( position, modelMatrix );

					#include <begin_vertex>
					#include <project_vertex>

				}
			`,fragmentShader:`

				uniform sampler2D tEquirect;

				varying vec3 vWorldDirection;

				#include <common>

				void main() {

					vec3 direction = normalize( vWorldDirection );

					vec2 sampleUV = equirectUv( direction );

					gl_FragColor = texture2D( tEquirect, sampleUV );

				}
			`},s=new hn(5,5,5),r=new an({name:"CubemapFromEquirect",uniforms:ki(n.uniforms),vertexShader:n.vertexShader,fragmentShader:n.fragmentShader,side:kt,blending:In});r.uniforms.tEquirect.value=t;let a=new tt(s,r),o=t.minFilter;return t.minFilter===Zn&&(t.minFilter=gt),new La(1,10,this).update(e,a),t.minFilter=o,a.geometry.dispose(),a.material.dispose(),this}clear(e,t,n,s){let r=e.getRenderTarget();for(let a=0;a<6;a++)e.setRenderTarget(this,a),e.clear(t,n,s);e.setRenderTarget(r)}},ma=new L,Xh=new L,Yh=new Oe,tn=class{constructor(e=new L(1,0,0),t=0){this.isPlane=!0,this.normal=e,this.constant=t}set(e,t){return this.normal.copy(e),this.constant=t,this}setComponents(e,t,n,s){return this.normal.set(e,t,n),this.constant=s,this}setFromNormalAndCoplanarPoint(e,t){return this.normal.copy(e),this.constant=-t.dot(this.normal),this}setFromCoplanarPoints(e,t,n){let s=ma.subVectors(n,t).cross(Xh.subVectors(e,t)).normalize();return this.setFromNormalAndCoplanarPoint(s,e),this}copy(e){return this.normal.copy(e.normal),this.constant=e.constant,this}normalize(){let e=1/this.normal.length();return this.normal.multiplyScalar(e),this.constant*=e,this}negate(){return this.constant*=-1,this.normal.negate(),this}distanceToPoint(e){return this.normal.dot(e)+this.constant}distanceToSphere(e){return this.distanceToPoint(e.center)-e.radius}projectPoint(e,t){return t.copy(e).addScaledVector(this.normal,-this.distanceToPoint(e))}intersectLine(e,t){let n=e.delta(ma),s=this.normal.dot(n);if(s===0)return this.distanceToPoint(e.start)===0?t.copy(e.start):null;let r=-(e.start.dot(this.normal)+this.constant)/s;return r<0||r>1?null:t.copy(e.start).addScaledVector(n,r)}intersectsLine(e){let t=this.distanceToPoint(e.start),n=this.distanceToPoint(e.end);return t<0&&n>0||n<0&&t>0}intersectsBox(e){return e.intersectsPlane(this)}intersectsSphere(e){return e.intersectsPlane(this)}coplanarPoint(e){return e.copy(this.normal).multiplyScalar(-this.constant)}applyMatrix4(e,t){let n=t||Yh.getNormalMatrix(e),s=this.coplanarPoint(ma).applyMatrix4(e),r=this.normal.applyMatrix3(n).normalize();return this.constant=-s.dot(r),this}translate(e){return this.constant-=e.dot(this.normal),this}equals(e){return e.normal.equals(this.normal)&&e.constant===this.constant}clone(){return new this.constructor().copy(this)}},qn=new _n,zs=new L,as=class{constructor(e=new tn,t=new tn,n=new tn,s=new tn,r=new tn,a=new tn){this.planes=[e,t,n,s,r,a]}set(e,t,n,s,r,a){let o=this.planes;return o[0].copy(e),o[1].copy(t),o[2].copy(n),o[3].copy(s),o[4].copy(r),o[5].copy(a),this}copy(e){let t=this.planes;for(let n=0;n<6;n++)t[n].copy(e.planes[n]);return this}setFromProjectionMatrix(e,t=En){let n=this.planes,s=e.elements,r=s[0],a=s[1],o=s[2],l=s[3],d=s[4],c=s[5],h=s[6],u=s[7],p=s[8],x=s[9],g=s[10],m=s[11],f=s[12],_=s[13],y=s[14],M=s[15];if(n[0].setComponents(l-r,u-d,m-p,M-f).normalize(),n[1].setComponents(l+r,u+d,m+p,M+f).normalize(),n[2].setComponents(l+a,u+c,m+x,M+_).normalize(),n[3].setComponents(l-a,u-c,m-x,M-_).normalize(),n[4].setComponents(l-o,u-h,m-g,M-y).normalize(),t===En)n[5].setComponents(l+o,u+h,m+g,M+y).normalize();else if(t===tr)n[5].setComponents(o,h,g,y).normalize();else throw new Error("THREE.Frustum.setFromProjectionMatrix(): Invalid coordinate system: "+t);return this}intersectsObject(e){if(e.boundingSphere!==void 0)e.boundingSphere===null&&e.computeBoundingSphere(),qn.copy(e.boundingSphere).applyMatrix4(e.matrixWorld);else{let t=e.geometry;t.boundingSphere===null&&t.computeBoundingSphere(),qn.copy(t.boundingSphere).applyMatrix4(e.matrixWorld)}return this.intersectsSphere(qn)}intersectsSprite(e){return qn.center.set(0,0,0),qn.radius=.7071067811865476,qn.applyMatrix4(e.matrixWorld),this.intersectsSphere(qn)}intersectsSphere(e){let t=this.planes,n=e.center,s=-e.radius;for(let r=0;r<6;r++)if(t[r].distanceToPoint(n)<s)return!1;return!0}intersectsBox(e){let t=this.planes;for(let n=0;n<6;n++){let s=t[n];if(zs.x=s.normal.x>0?e.max.x:e.min.x,zs.y=s.normal.y>0?e.max.y:e.min.y,zs.z=s.normal.z>0?e.max.z:e.min.z,s.distanceToPoint(zs)<0)return!1}return!0}containsPoint(e){let t=this.planes;for(let n=0;n<6;n++)if(t[n].distanceToPoint(e)<0)return!1;return!0}clone(){return new this.constructor().copy(this)}};function Od(){let i=null,e=!1,t=null,n=null;function s(r,a){t(r,a),n=i.requestAnimationFrame(s)}return{start:function(){e!==!0&&t!==null&&(n=i.requestAnimationFrame(s),e=!0)},stop:function(){i.cancelAnimationFrame(n),e=!1},setAnimationLoop:function(r){t=r},setContext:function(r){i=r}}}function $h(i,e){let t=e.isWebGL2,n=new WeakMap;function s(d,c){let h=d.array,u=d.usage,p=h.byteLength,x=i.createBuffer();i.bindBuffer(c,x),i.bufferData(c,h,u),d.onUploadCallback();let g;if(h instanceof Float32Array)g=i.FLOAT;else if(h instanceof Uint16Array)if(d.isFloat16BufferAttribute)if(t)g=i.HALF_FLOAT;else throw new Error("THREE.WebGLAttributes: Usage of Float16BufferAttribute requires WebGL2.");else g=i.UNSIGNED_SHORT;else if(h instanceof Int16Array)g=i.SHORT;else if(h instanceof Uint32Array)g=i.UNSIGNED_INT;else if(h instanceof Int32Array)g=i.INT;else if(h instanceof Int8Array)g=i.BYTE;else if(h instanceof Uint8Array)g=i.UNSIGNED_BYTE;else if(h instanceof Uint8ClampedArray)g=i.UNSIGNED_BYTE;else throw new Error("THREE.WebGLAttributes: Unsupported buffer data format: "+h);return{buffer:x,type:g,bytesPerElement:h.BYTES_PER_ELEMENT,version:d.version,size:p}}function r(d,c,h){let u=c.array,p=c._updateRange,x=c.updateRanges;if(i.bindBuffer(h,d),p.count===-1&&x.length===0&&i.bufferSubData(h,0,u),x.length!==0){for(let g=0,m=x.length;g<m;g++){let f=x[g];t?i.bufferSubData(h,f.start*u.BYTES_PER_ELEMENT,u,f.start,f.count):i.bufferSubData(h,f.start*u.BYTES_PER_ELEMENT,u.subarray(f.start,f.start+f.count))}c.clearUpdateRanges()}p.count!==-1&&(t?i.bufferSubData(h,p.offset*u.BYTES_PER_ELEMENT,u,p.offset,p.count):i.bufferSubData(h,p.offset*u.BYTES_PER_ELEMENT,u.subarray(p.offset,p.offset+p.count)),p.count=-1),c.onUploadCallback()}function a(d){return d.isInterleavedBufferAttribute&&(d=d.data),n.get(d)}function o(d){d.isInterleavedBufferAttribute&&(d=d.data);let c=n.get(d);c&&(i.deleteBuffer(c.buffer),n.delete(d))}function l(d,c){if(d.isGLBufferAttribute){let u=n.get(d);(!u||u.version<d.version)&&n.set(d,{buffer:d.buffer,type:d.type,bytesPerElement:d.elementSize,version:d.version});return}d.isInterleavedBufferAttribute&&(d=d.data);let h=n.get(d);if(h===void 0)n.set(d,s(d,c));else if(h.version<d.version){if(h.size!==d.array.byteLength)throw new Error("THREE.WebGLAttributes: The size of the buffer attribute's array buffer does not match the original size. Resizing buffer attributes is not supported.");r(h.buffer,d,c),h.version=d.version}}return{get:a,remove:o,update:l}}var os=class i extends At{constructor(e=1,t=1,n=1,s=1){super(),this.type="PlaneGeometry",this.parameters={width:e,height:t,widthSegments:n,heightSegments:s};let r=e/2,a=t/2,o=Math.floor(n),l=Math.floor(s),d=o+1,c=l+1,h=e/o,u=t/l,p=[],x=[],g=[],m=[];for(let f=0;f<c;f++){let _=f*u-a;for(let y=0;y<d;y++){let M=y*h-r;x.push(M,-_,0),g.push(0,0,1),m.push(y/o),m.push(1-f/l)}}for(let f=0;f<l;f++)for(let _=0;_<o;_++){let y=_+d*f,M=_+d*(f+1),B=_+1+d*(f+1),T=_+1+d*f;p.push(y,M,T),p.push(M,B,T)}this.setIndex(p),this.setAttribute("position",new qt(x,3)),this.setAttribute("normal",new qt(g,3)),this.setAttribute("uv",new qt(m,2))}copy(e){return super.copy(e),this.parameters=Object.assign({},e.parameters),this}static fromJSON(e){return new i(e.width,e.height,e.widthSegments,e.heightSegments)}},jh=`#ifdef USE_ALPHAHASH
	if ( diffuseColor.a < getAlphaHashThreshold( vPosition ) ) discard;
#endif`,Kh=`#ifdef USE_ALPHAHASH
	const float ALPHA_HASH_SCALE = 0.05;
	float hash2D( vec2 value ) {
		return fract( 1.0e4 * sin( 17.0 * value.x + 0.1 * value.y ) * ( 0.1 + abs( sin( 13.0 * value.y + value.x ) ) ) );
	}
	float hash3D( vec3 value ) {
		return hash2D( vec2( hash2D( value.xy ), value.z ) );
	}
	float getAlphaHashThreshold( vec3 position ) {
		float maxDeriv = max(
			length( dFdx( position.xyz ) ),
			length( dFdy( position.xyz ) )
		);
		float pixScale = 1.0 / ( ALPHA_HASH_SCALE * maxDeriv );
		vec2 pixScales = vec2(
			exp2( floor( log2( pixScale ) ) ),
			exp2( ceil( log2( pixScale ) ) )
		);
		vec2 alpha = vec2(
			hash3D( floor( pixScales.x * position.xyz ) ),
			hash3D( floor( pixScales.y * position.xyz ) )
		);
		float lerpFactor = fract( log2( pixScale ) );
		float x = ( 1.0 - lerpFactor ) * alpha.x + lerpFactor * alpha.y;
		float a = min( lerpFactor, 1.0 - lerpFactor );
		vec3 cases = vec3(
			x * x / ( 2.0 * a * ( 1.0 - a ) ),
			( x - 0.5 * a ) / ( 1.0 - a ),
			1.0 - ( ( 1.0 - x ) * ( 1.0 - x ) / ( 2.0 * a * ( 1.0 - a ) ) )
		);
		float threshold = ( x < ( 1.0 - a ) )
			? ( ( x < a ) ? cases.x : cases.y )
			: cases.z;
		return clamp( threshold , 1.0e-6, 1.0 );
	}
#endif`,Jh=`#ifdef USE_ALPHAMAP
	diffuseColor.a *= texture2D( alphaMap, vAlphaMapUv ).g;
#endif`,Zh=`#ifdef USE_ALPHAMAP
	uniform sampler2D alphaMap;
#endif`,Qh=`#ifdef USE_ALPHATEST
	if ( diffuseColor.a < alphaTest ) discard;
#endif`,ep=`#ifdef USE_ALPHATEST
	uniform float alphaTest;
#endif`,tp=`#ifdef USE_AOMAP
	float ambientOcclusion = ( texture2D( aoMap, vAoMapUv ).r - 1.0 ) * aoMapIntensity + 1.0;
	reflectedLight.indirectDiffuse *= ambientOcclusion;
	#if defined( USE_CLEARCOAT )
		clearcoatSpecularIndirect *= ambientOcclusion;
	#endif
	#if defined( USE_SHEEN )
		sheenSpecularIndirect *= ambientOcclusion;
	#endif
	#if defined( USE_ENVMAP ) && defined( STANDARD )
		float dotNV = saturate( dot( geometryNormal, geometryViewDir ) );
		reflectedLight.indirectSpecular *= computeSpecularOcclusion( dotNV, ambientOcclusion, material.roughness );
	#endif
#endif`,np=`#ifdef USE_AOMAP
	uniform sampler2D aoMap;
	uniform float aoMapIntensity;
#endif`,ip=`#ifdef USE_BATCHING
	attribute float batchId;
	uniform highp sampler2D batchingTexture;
	mat4 getBatchingMatrix( const in float i ) {
		int size = textureSize( batchingTexture, 0 ).x;
		int j = int( i ) * 4;
		int x = j % size;
		int y = j / size;
		vec4 v1 = texelFetch( batchingTexture, ivec2( x, y ), 0 );
		vec4 v2 = texelFetch( batchingTexture, ivec2( x + 1, y ), 0 );
		vec4 v3 = texelFetch( batchingTexture, ivec2( x + 2, y ), 0 );
		vec4 v4 = texelFetch( batchingTexture, ivec2( x + 3, y ), 0 );
		return mat4( v1, v2, v3, v4 );
	}
#endif`,sp=`#ifdef USE_BATCHING
	mat4 batchingMatrix = getBatchingMatrix( batchId );
#endif`,rp=`vec3 transformed = vec3( position );
#ifdef USE_ALPHAHASH
	vPosition = vec3( position );
#endif`,ap=`vec3 objectNormal = vec3( normal );
#ifdef USE_TANGENT
	vec3 objectTangent = vec3( tangent.xyz );
#endif`,op=`float G_BlinnPhong_Implicit( ) {
	return 0.25;
}
float D_BlinnPhong( const in float shininess, const in float dotNH ) {
	return RECIPROCAL_PI * ( shininess * 0.5 + 1.0 ) * pow( dotNH, shininess );
}
vec3 BRDF_BlinnPhong( const in vec3 lightDir, const in vec3 viewDir, const in vec3 normal, const in vec3 specularColor, const in float shininess ) {
	vec3 halfDir = normalize( lightDir + viewDir );
	float dotNH = saturate( dot( normal, halfDir ) );
	float dotVH = saturate( dot( viewDir, halfDir ) );
	vec3 F = F_Schlick( specularColor, 1.0, dotVH );
	float G = G_BlinnPhong_Implicit( );
	float D = D_BlinnPhong( shininess, dotNH );
	return F * ( G * D );
} // validated`,lp=`#ifdef USE_IRIDESCENCE
	const mat3 XYZ_TO_REC709 = mat3(
		 3.2404542, -0.9692660,  0.0556434,
		-1.5371385,  1.8760108, -0.2040259,
		-0.4985314,  0.0415560,  1.0572252
	);
	vec3 Fresnel0ToIor( vec3 fresnel0 ) {
		vec3 sqrtF0 = sqrt( fresnel0 );
		return ( vec3( 1.0 ) + sqrtF0 ) / ( vec3( 1.0 ) - sqrtF0 );
	}
	vec3 IorToFresnel0( vec3 transmittedIor, float incidentIor ) {
		return pow2( ( transmittedIor - vec3( incidentIor ) ) / ( transmittedIor + vec3( incidentIor ) ) );
	}
	float IorToFresnel0( float transmittedIor, float incidentIor ) {
		return pow2( ( transmittedIor - incidentIor ) / ( transmittedIor + incidentIor ));
	}
	vec3 evalSensitivity( float OPD, vec3 shift ) {
		float phase = 2.0 * PI * OPD * 1.0e-9;
		vec3 val = vec3( 5.4856e-13, 4.4201e-13, 5.2481e-13 );
		vec3 pos = vec3( 1.6810e+06, 1.7953e+06, 2.2084e+06 );
		vec3 var = vec3( 4.3278e+09, 9.3046e+09, 6.6121e+09 );
		vec3 xyz = val * sqrt( 2.0 * PI * var ) * cos( pos * phase + shift ) * exp( - pow2( phase ) * var );
		xyz.x += 9.7470e-14 * sqrt( 2.0 * PI * 4.5282e+09 ) * cos( 2.2399e+06 * phase + shift[ 0 ] ) * exp( - 4.5282e+09 * pow2( phase ) );
		xyz /= 1.0685e-7;
		vec3 rgb = XYZ_TO_REC709 * xyz;
		return rgb;
	}
	vec3 evalIridescence( float outsideIOR, float eta2, float cosTheta1, float thinFilmThickness, vec3 baseF0 ) {
		vec3 I;
		float iridescenceIOR = mix( outsideIOR, eta2, smoothstep( 0.0, 0.03, thinFilmThickness ) );
		float sinTheta2Sq = pow2( outsideIOR / iridescenceIOR ) * ( 1.0 - pow2( cosTheta1 ) );
		float cosTheta2Sq = 1.0 - sinTheta2Sq;
		if ( cosTheta2Sq < 0.0 ) {
			return vec3( 1.0 );
		}
		float cosTheta2 = sqrt( cosTheta2Sq );
		float R0 = IorToFresnel0( iridescenceIOR, outsideIOR );
		float R12 = F_Schlick( R0, 1.0, cosTheta1 );
		float T121 = 1.0 - R12;
		float phi12 = 0.0;
		if ( iridescenceIOR < outsideIOR ) phi12 = PI;
		float phi21 = PI - phi12;
		vec3 baseIOR = Fresnel0ToIor( clamp( baseF0, 0.0, 0.9999 ) );		vec3 R1 = IorToFresnel0( baseIOR, iridescenceIOR );
		vec3 R23 = F_Schlick( R1, 1.0, cosTheta2 );
		vec3 phi23 = vec3( 0.0 );
		if ( baseIOR[ 0 ] < iridescenceIOR ) phi23[ 0 ] = PI;
		if ( baseIOR[ 1 ] < iridescenceIOR ) phi23[ 1 ] = PI;
		if ( baseIOR[ 2 ] < iridescenceIOR ) phi23[ 2 ] = PI;
		float OPD = 2.0 * iridescenceIOR * thinFilmThickness * cosTheta2;
		vec3 phi = vec3( phi21 ) + phi23;
		vec3 R123 = clamp( R12 * R23, 1e-5, 0.9999 );
		vec3 r123 = sqrt( R123 );
		vec3 Rs = pow2( T121 ) * R23 / ( vec3( 1.0 ) - R123 );
		vec3 C0 = R12 + Rs;
		I = C0;
		vec3 Cm = Rs - T121;
		for ( int m = 1; m <= 2; ++ m ) {
			Cm *= r123;
			vec3 Sm = 2.0 * evalSensitivity( float( m ) * OPD, float( m ) * phi );
			I += Cm * Sm;
		}
		return max( I, vec3( 0.0 ) );
	}
#endif`,dp=`#ifdef USE_BUMPMAP
	uniform sampler2D bumpMap;
	uniform float bumpScale;
	vec2 dHdxy_fwd() {
		vec2 dSTdx = dFdx( vBumpMapUv );
		vec2 dSTdy = dFdy( vBumpMapUv );
		float Hll = bumpScale * texture2D( bumpMap, vBumpMapUv ).x;
		float dBx = bumpScale * texture2D( bumpMap, vBumpMapUv + dSTdx ).x - Hll;
		float dBy = bumpScale * texture2D( bumpMap, vBumpMapUv + dSTdy ).x - Hll;
		return vec2( dBx, dBy );
	}
	vec3 perturbNormalArb( vec3 surf_pos, vec3 surf_norm, vec2 dHdxy, float faceDirection ) {
		vec3 vSigmaX = normalize( dFdx( surf_pos.xyz ) );
		vec3 vSigmaY = normalize( dFdy( surf_pos.xyz ) );
		vec3 vN = surf_norm;
		vec3 R1 = cross( vSigmaY, vN );
		vec3 R2 = cross( vN, vSigmaX );
		float fDet = dot( vSigmaX, R1 ) * faceDirection;
		vec3 vGrad = sign( fDet ) * ( dHdxy.x * R1 + dHdxy.y * R2 );
		return normalize( abs( fDet ) * surf_norm - vGrad );
	}
#endif`,cp=`#if NUM_CLIPPING_PLANES > 0
	vec4 plane;
	#pragma unroll_loop_start
	for ( int i = 0; i < UNION_CLIPPING_PLANES; i ++ ) {
		plane = clippingPlanes[ i ];
		if ( dot( vClipPosition, plane.xyz ) > plane.w ) discard;
	}
	#pragma unroll_loop_end
	#if UNION_CLIPPING_PLANES < NUM_CLIPPING_PLANES
		bool clipped = true;
		#pragma unroll_loop_start
		for ( int i = UNION_CLIPPING_PLANES; i < NUM_CLIPPING_PLANES; i ++ ) {
			plane = clippingPlanes[ i ];
			clipped = ( dot( vClipPosition, plane.xyz ) > plane.w ) && clipped;
		}
		#pragma unroll_loop_end
		if ( clipped ) discard;
	#endif
#endif`,up=`#if NUM_CLIPPING_PLANES > 0
	varying vec3 vClipPosition;
	uniform vec4 clippingPlanes[ NUM_CLIPPING_PLANES ];
#endif`,hp=`#if NUM_CLIPPING_PLANES > 0
	varying vec3 vClipPosition;
#endif`,pp=`#if NUM_CLIPPING_PLANES > 0
	vClipPosition = - mvPosition.xyz;
#endif`,fp=`#if defined( USE_COLOR_ALPHA )
	diffuseColor *= vColor;
#elif defined( USE_COLOR )
	diffuseColor.rgb *= vColor;
#endif`,mp=`#if defined( USE_COLOR_ALPHA )
	varying vec4 vColor;
#elif defined( USE_COLOR )
	varying vec3 vColor;
#endif`,xp=`#if defined( USE_COLOR_ALPHA )
	varying vec4 vColor;
#elif defined( USE_COLOR ) || defined( USE_INSTANCING_COLOR )
	varying vec3 vColor;
#endif`,gp=`#if defined( USE_COLOR_ALPHA )
	vColor = vec4( 1.0 );
#elif defined( USE_COLOR ) || defined( USE_INSTANCING_COLOR )
	vColor = vec3( 1.0 );
#endif
#ifdef USE_COLOR
	vColor *= color;
#endif
#ifdef USE_INSTANCING_COLOR
	vColor.xyz *= instanceColor.xyz;
#endif`,yp=`#define PI 3.141592653589793
#define PI2 6.283185307179586
#define PI_HALF 1.5707963267948966
#define RECIPROCAL_PI 0.3183098861837907
#define RECIPROCAL_PI2 0.15915494309189535
#define EPSILON 1e-6
#ifndef saturate
#define saturate( a ) clamp( a, 0.0, 1.0 )
#endif
#define whiteComplement( a ) ( 1.0 - saturate( a ) )
float pow2( const in float x ) { return x*x; }
vec3 pow2( const in vec3 x ) { return x*x; }
float pow3( const in float x ) { return x*x*x; }
float pow4( const in float x ) { float x2 = x*x; return x2*x2; }
float max3( const in vec3 v ) { return max( max( v.x, v.y ), v.z ); }
float average( const in vec3 v ) { return dot( v, vec3( 0.3333333 ) ); }
highp float rand( const in vec2 uv ) {
	const highp float a = 12.9898, b = 78.233, c = 43758.5453;
	highp float dt = dot( uv.xy, vec2( a,b ) ), sn = mod( dt, PI );
	return fract( sin( sn ) * c );
}
#ifdef HIGH_PRECISION
	float precisionSafeLength( vec3 v ) { return length( v ); }
#else
	float precisionSafeLength( vec3 v ) {
		float maxComponent = max3( abs( v ) );
		return length( v / maxComponent ) * maxComponent;
	}
#endif
struct IncidentLight {
	vec3 color;
	vec3 direction;
	bool visible;
};
struct ReflectedLight {
	vec3 directDiffuse;
	vec3 directSpecular;
	vec3 indirectDiffuse;
	vec3 indirectSpecular;
};
#ifdef USE_ALPHAHASH
	varying vec3 vPosition;
#endif
vec3 transformDirection( in vec3 dir, in mat4 matrix ) {
	return normalize( ( matrix * vec4( dir, 0.0 ) ).xyz );
}
vec3 inverseTransformDirection( in vec3 dir, in mat4 matrix ) {
	return normalize( ( vec4( dir, 0.0 ) * matrix ).xyz );
}
mat3 transposeMat3( const in mat3 m ) {
	mat3 tmp;
	tmp[ 0 ] = vec3( m[ 0 ].x, m[ 1 ].x, m[ 2 ].x );
	tmp[ 1 ] = vec3( m[ 0 ].y, m[ 1 ].y, m[ 2 ].y );
	tmp[ 2 ] = vec3( m[ 0 ].z, m[ 1 ].z, m[ 2 ].z );
	return tmp;
}
float luminance( const in vec3 rgb ) {
	const vec3 weights = vec3( 0.2126729, 0.7151522, 0.0721750 );
	return dot( weights, rgb );
}
bool isPerspectiveMatrix( mat4 m ) {
	return m[ 2 ][ 3 ] == - 1.0;
}
vec2 equirectUv( in vec3 dir ) {
	float u = atan( dir.z, dir.x ) * RECIPROCAL_PI2 + 0.5;
	float v = asin( clamp( dir.y, - 1.0, 1.0 ) ) * RECIPROCAL_PI + 0.5;
	return vec2( u, v );
}
vec3 BRDF_Lambert( const in vec3 diffuseColor ) {
	return RECIPROCAL_PI * diffuseColor;
}
vec3 F_Schlick( const in vec3 f0, const in float f90, const in float dotVH ) {
	float fresnel = exp2( ( - 5.55473 * dotVH - 6.98316 ) * dotVH );
	return f0 * ( 1.0 - fresnel ) + ( f90 * fresnel );
}
float F_Schlick( const in float f0, const in float f90, const in float dotVH ) {
	float fresnel = exp2( ( - 5.55473 * dotVH - 6.98316 ) * dotVH );
	return f0 * ( 1.0 - fresnel ) + ( f90 * fresnel );
} // validated`,Sp=`#ifdef ENVMAP_TYPE_CUBE_UV
	#define cubeUV_minMipLevel 4.0
	#define cubeUV_minTileSize 16.0
	float getFace( vec3 direction ) {
		vec3 absDirection = abs( direction );
		float face = - 1.0;
		if ( absDirection.x > absDirection.z ) {
			if ( absDirection.x > absDirection.y )
				face = direction.x > 0.0 ? 0.0 : 3.0;
			else
				face = direction.y > 0.0 ? 1.0 : 4.0;
		} else {
			if ( absDirection.z > absDirection.y )
				face = direction.z > 0.0 ? 2.0 : 5.0;
			else
				face = direction.y > 0.0 ? 1.0 : 4.0;
		}
		return face;
	}
	vec2 getUV( vec3 direction, float face ) {
		vec2 uv;
		if ( face == 0.0 ) {
			uv = vec2( direction.z, direction.y ) / abs( direction.x );
		} else if ( face == 1.0 ) {
			uv = vec2( - direction.x, - direction.z ) / abs( direction.y );
		} else if ( face == 2.0 ) {
			uv = vec2( - direction.x, direction.y ) / abs( direction.z );
		} else if ( face == 3.0 ) {
			uv = vec2( - direction.z, direction.y ) / abs( direction.x );
		} else if ( face == 4.0 ) {
			uv = vec2( - direction.x, direction.z ) / abs( direction.y );
		} else {
			uv = vec2( direction.x, direction.y ) / abs( direction.z );
		}
		return 0.5 * ( uv + 1.0 );
	}
	vec3 bilinearCubeUV( sampler2D envMap, vec3 direction, float mipInt ) {
		float face = getFace( direction );
		float filterInt = max( cubeUV_minMipLevel - mipInt, 0.0 );
		mipInt = max( mipInt, cubeUV_minMipLevel );
		float faceSize = exp2( mipInt );
		highp vec2 uv = getUV( direction, face ) * ( faceSize - 2.0 ) + 1.0;
		if ( face > 2.0 ) {
			uv.y += faceSize;
			face -= 3.0;
		}
		uv.x += face * faceSize;
		uv.x += filterInt * 3.0 * cubeUV_minTileSize;
		uv.y += 4.0 * ( exp2( CUBEUV_MAX_MIP ) - faceSize );
		uv.x *= CUBEUV_TEXEL_WIDTH;
		uv.y *= CUBEUV_TEXEL_HEIGHT;
		#ifdef texture2DGradEXT
			return texture2DGradEXT( envMap, uv, vec2( 0.0 ), vec2( 0.0 ) ).rgb;
		#else
			return texture2D( envMap, uv ).rgb;
		#endif
	}
	#define cubeUV_r0 1.0
	#define cubeUV_m0 - 2.0
	#define cubeUV_r1 0.8
	#define cubeUV_m1 - 1.0
	#define cubeUV_r4 0.4
	#define cubeUV_m4 2.0
	#define cubeUV_r5 0.305
	#define cubeUV_m5 3.0
	#define cubeUV_r6 0.21
	#define cubeUV_m6 4.0
	float roughnessToMip( float roughness ) {
		float mip = 0.0;
		if ( roughness >= cubeUV_r1 ) {
			mip = ( cubeUV_r0 - roughness ) * ( cubeUV_m1 - cubeUV_m0 ) / ( cubeUV_r0 - cubeUV_r1 ) + cubeUV_m0;
		} else if ( roughness >= cubeUV_r4 ) {
			mip = ( cubeUV_r1 - roughness ) * ( cubeUV_m4 - cubeUV_m1 ) / ( cubeUV_r1 - cubeUV_r4 ) + cubeUV_m1;
		} else if ( roughness >= cubeUV_r5 ) {
			mip = ( cubeUV_r4 - roughness ) * ( cubeUV_m5 - cubeUV_m4 ) / ( cubeUV_r4 - cubeUV_r5 ) + cubeUV_m4;
		} else if ( roughness >= cubeUV_r6 ) {
			mip = ( cubeUV_r5 - roughness ) * ( cubeUV_m6 - cubeUV_m5 ) / ( cubeUV_r5 - cubeUV_r6 ) + cubeUV_m5;
		} else {
			mip = - 2.0 * log2( 1.16 * roughness );		}
		return mip;
	}
	vec4 textureCubeUV( sampler2D envMap, vec3 sampleDir, float roughness ) {
		float mip = clamp( roughnessToMip( roughness ), cubeUV_m0, CUBEUV_MAX_MIP );
		float mipF = fract( mip );
		float mipInt = floor( mip );
		vec3 color0 = bilinearCubeUV( envMap, sampleDir, mipInt );
		if ( mipF == 0.0 ) {
			return vec4( color0, 1.0 );
		} else {
			vec3 color1 = bilinearCubeUV( envMap, sampleDir, mipInt + 1.0 );
			return vec4( mix( color0, color1, mipF ), 1.0 );
		}
	}
#endif`,bp=`vec3 transformedNormal = objectNormal;
#ifdef USE_TANGENT
	vec3 transformedTangent = objectTangent;
#endif
#ifdef USE_BATCHING
	mat3 bm = mat3( batchingMatrix );
	transformedNormal /= vec3( dot( bm[ 0 ], bm[ 0 ] ), dot( bm[ 1 ], bm[ 1 ] ), dot( bm[ 2 ], bm[ 2 ] ) );
	transformedNormal = bm * transformedNormal;
	#ifdef USE_TANGENT
		transformedTangent = bm * transformedTangent;
	#endif
#endif
#ifdef USE_INSTANCING
	mat3 im = mat3( instanceMatrix );
	transformedNormal /= vec3( dot( im[ 0 ], im[ 0 ] ), dot( im[ 1 ], im[ 1 ] ), dot( im[ 2 ], im[ 2 ] ) );
	transformedNormal = im * transformedNormal;
	#ifdef USE_TANGENT
		transformedTangent = im * transformedTangent;
	#endif
#endif
transformedNormal = normalMatrix * transformedNormal;
#ifdef FLIP_SIDED
	transformedNormal = - transformedNormal;
#endif
#ifdef USE_TANGENT
	transformedTangent = ( modelViewMatrix * vec4( transformedTangent, 0.0 ) ).xyz;
	#ifdef FLIP_SIDED
		transformedTangent = - transformedTangent;
	#endif
#endif`,Cp=`#ifdef USE_DISPLACEMENTMAP
	uniform sampler2D displacementMap;
	uniform float displacementScale;
	uniform float displacementBias;
#endif`,Ep=`#ifdef USE_DISPLACEMENTMAP
	transformed += normalize( objectNormal ) * ( texture2D( displacementMap, vDisplacementMapUv ).x * displacementScale + displacementBias );
#endif`,vp=`#ifdef USE_EMISSIVEMAP
	vec4 emissiveColor = texture2D( emissiveMap, vEmissiveMapUv );
	totalEmissiveRadiance *= emissiveColor.rgb;
#endif`,_p=`#ifdef USE_EMISSIVEMAP
	uniform sampler2D emissiveMap;
#endif`,Mp="gl_FragColor = linearToOutputTexel( gl_FragColor );",Ap=`
const mat3 LINEAR_SRGB_TO_LINEAR_DISPLAY_P3 = mat3(
	vec3( 0.8224621, 0.177538, 0.0 ),
	vec3( 0.0331941, 0.9668058, 0.0 ),
	vec3( 0.0170827, 0.0723974, 0.9105199 )
);
const mat3 LINEAR_DISPLAY_P3_TO_LINEAR_SRGB = mat3(
	vec3( 1.2249401, - 0.2249404, 0.0 ),
	vec3( - 0.0420569, 1.0420571, 0.0 ),
	vec3( - 0.0196376, - 0.0786361, 1.0982735 )
);
vec4 LinearSRGBToLinearDisplayP3( in vec4 value ) {
	return vec4( value.rgb * LINEAR_SRGB_TO_LINEAR_DISPLAY_P3, value.a );
}
vec4 LinearDisplayP3ToLinearSRGB( in vec4 value ) {
	return vec4( value.rgb * LINEAR_DISPLAY_P3_TO_LINEAR_SRGB, value.a );
}
vec4 LinearTransferOETF( in vec4 value ) {
	return value;
}
vec4 sRGBTransferOETF( in vec4 value ) {
	return vec4( mix( pow( value.rgb, vec3( 0.41666 ) ) * 1.055 - vec3( 0.055 ), value.rgb * 12.92, vec3( lessThanEqual( value.rgb, vec3( 0.0031308 ) ) ) ), value.a );
}
vec4 LinearToLinear( in vec4 value ) {
	return value;
}
vec4 LinearTosRGB( in vec4 value ) {
	return sRGBTransferOETF( value );
}`,wp=`#ifdef USE_ENVMAP
	#ifdef ENV_WORLDPOS
		vec3 cameraToFrag;
		if ( isOrthographic ) {
			cameraToFrag = normalize( vec3( - viewMatrix[ 0 ][ 2 ], - viewMatrix[ 1 ][ 2 ], - viewMatrix[ 2 ][ 2 ] ) );
		} else {
			cameraToFrag = normalize( vWorldPosition - cameraPosition );
		}
		vec3 worldNormal = inverseTransformDirection( normal, viewMatrix );
		#ifdef ENVMAP_MODE_REFLECTION
			vec3 reflectVec = reflect( cameraToFrag, worldNormal );
		#else
			vec3 reflectVec = refract( cameraToFrag, worldNormal, refractionRatio );
		#endif
	#else
		vec3 reflectVec = vReflect;
	#endif
	#ifdef ENVMAP_TYPE_CUBE
		vec4 envColor = textureCube( envMap, vec3( flipEnvMap * reflectVec.x, reflectVec.yz ) );
	#else
		vec4 envColor = vec4( 0.0 );
	#endif
	#ifdef ENVMAP_BLENDING_MULTIPLY
		outgoingLight = mix( outgoingLight, outgoingLight * envColor.xyz, specularStrength * reflectivity );
	#elif defined( ENVMAP_BLENDING_MIX )
		outgoingLight = mix( outgoingLight, envColor.xyz, specularStrength * reflectivity );
	#elif defined( ENVMAP_BLENDING_ADD )
		outgoingLight += envColor.xyz * specularStrength * reflectivity;
	#endif
#endif`,Tp=`#ifdef USE_ENVMAP
	uniform float envMapIntensity;
	uniform float flipEnvMap;
	#ifdef ENVMAP_TYPE_CUBE
		uniform samplerCube envMap;
	#else
		uniform sampler2D envMap;
	#endif

#endif`,Rp=`#ifdef USE_ENVMAP
	uniform float reflectivity;
	#if defined( USE_BUMPMAP ) || defined( USE_NORMALMAP ) || defined( PHONG ) || defined( LAMBERT )
		#define ENV_WORLDPOS
	#endif
	#ifdef ENV_WORLDPOS
		varying vec3 vWorldPosition;
		uniform float refractionRatio;
	#else
		varying vec3 vReflect;
	#endif
#endif`,Bp=`#ifdef USE_ENVMAP
	#if defined( USE_BUMPMAP ) || defined( USE_NORMALMAP ) || defined( PHONG ) || defined( LAMBERT )
		#define ENV_WORLDPOS
	#endif
	#ifdef ENV_WORLDPOS

		varying vec3 vWorldPosition;
	#else
		varying vec3 vReflect;
		uniform float refractionRatio;
	#endif
#endif`,Dp=`#ifdef USE_ENVMAP
	#ifdef ENV_WORLDPOS
		vWorldPosition = worldPosition.xyz;
	#else
		vec3 cameraToVertex;
		if ( isOrthographic ) {
			cameraToVertex = normalize( vec3( - viewMatrix[ 0 ][ 2 ], - viewMatrix[ 1 ][ 2 ], - viewMatrix[ 2 ][ 2 ] ) );
		} else {
			cameraToVertex = normalize( worldPosition.xyz - cameraPosition );
		}
		vec3 worldNormal = inverseTransformDirection( transformedNormal, viewMatrix );
		#ifdef ENVMAP_MODE_REFLECTION
			vReflect = reflect( cameraToVertex, worldNormal );
		#else
			vReflect = refract( cameraToVertex, worldNormal, refractionRatio );
		#endif
	#endif
#endif`,Lp=`#ifdef USE_FOG
	vFogDepth = - mvPosition.z;
#endif`,Ip=`#ifdef USE_FOG
	varying float vFogDepth;
#endif`,Pp=`#ifdef USE_FOG
	#ifdef FOG_EXP2
		float fogFactor = 1.0 - exp( - fogDensity * fogDensity * vFogDepth * vFogDepth );
	#else
		float fogFactor = smoothstep( fogNear, fogFar, vFogDepth );
	#endif
	gl_FragColor.rgb = mix( gl_FragColor.rgb, fogColor, fogFactor );
#endif`,Fp=`#ifdef USE_FOG
	uniform vec3 fogColor;
	varying float vFogDepth;
	#ifdef FOG_EXP2
		uniform float fogDensity;
	#else
		uniform float fogNear;
		uniform float fogFar;
	#endif
#endif`,Np=`#ifdef USE_GRADIENTMAP
	uniform sampler2D gradientMap;
#endif
vec3 getGradientIrradiance( vec3 normal, vec3 lightDirection ) {
	float dotNL = dot( normal, lightDirection );
	vec2 coord = vec2( dotNL * 0.5 + 0.5, 0.0 );
	#ifdef USE_GRADIENTMAP
		return vec3( texture2D( gradientMap, coord ).r );
	#else
		vec2 fw = fwidth( coord ) * 0.5;
		return mix( vec3( 0.7 ), vec3( 1.0 ), smoothstep( 0.7 - fw.x, 0.7 + fw.x, coord.x ) );
	#endif
}`,Up=`#ifdef USE_LIGHTMAP
	vec4 lightMapTexel = texture2D( lightMap, vLightMapUv );
	vec3 lightMapIrradiance = lightMapTexel.rgb * lightMapIntensity;
	reflectedLight.indirectDiffuse += lightMapIrradiance;
#endif`,Op=`#ifdef USE_LIGHTMAP
	uniform sampler2D lightMap;
	uniform float lightMapIntensity;
#endif`,kp=`LambertMaterial material;
material.diffuseColor = diffuseColor.rgb;
material.specularStrength = specularStrength;`,Hp=`varying vec3 vViewPosition;
struct LambertMaterial {
	vec3 diffuseColor;
	float specularStrength;
};
void RE_Direct_Lambert( const in IncidentLight directLight, const in vec3 geometryPosition, const in vec3 geometryNormal, const in vec3 geometryViewDir, const in vec3 geometryClearcoatNormal, const in LambertMaterial material, inout ReflectedLight reflectedLight ) {
	float dotNL = saturate( dot( geometryNormal, directLight.direction ) );
	vec3 irradiance = dotNL * directLight.color;
	reflectedLight.directDiffuse += irradiance * BRDF_Lambert( material.diffuseColor );
}
void RE_IndirectDiffuse_Lambert( const in vec3 irradiance, const in vec3 geometryPosition, const in vec3 geometryNormal, const in vec3 geometryViewDir, const in vec3 geometryClearcoatNormal, const in LambertMaterial material, inout ReflectedLight reflectedLight ) {
	reflectedLight.indirectDiffuse += irradiance * BRDF_Lambert( material.diffuseColor );
}
#define RE_Direct				RE_Direct_Lambert
#define RE_IndirectDiffuse		RE_IndirectDiffuse_Lambert`,Gp=`uniform bool receiveShadow;
uniform vec3 ambientLightColor;
#if defined( USE_LIGHT_PROBES )
	uniform vec3 lightProbe[ 9 ];
#endif
vec3 shGetIrradianceAt( in vec3 normal, in vec3 shCoefficients[ 9 ] ) {
	float x = normal.x, y = normal.y, z = normal.z;
	vec3 result = shCoefficients[ 0 ] * 0.886227;
	result += shCoefficients[ 1 ] * 2.0 * 0.511664 * y;
	result += shCoefficients[ 2 ] * 2.0 * 0.511664 * z;
	result += shCoefficients[ 3 ] * 2.0 * 0.511664 * x;
	result += shCoefficients[ 4 ] * 2.0 * 0.429043 * x * y;
	result += shCoefficients[ 5 ] * 2.0 * 0.429043 * y * z;
	result += shCoefficients[ 6 ] * ( 0.743125 * z * z - 0.247708 );
	result += shCoefficients[ 7 ] * 2.0 * 0.429043 * x * z;
	result += shCoefficients[ 8 ] * 0.429043 * ( x * x - y * y );
	return result;
}
vec3 getLightProbeIrradiance( const in vec3 lightProbe[ 9 ], const in vec3 normal ) {
	vec3 worldNormal = inverseTransformDirection( normal, viewMatrix );
	vec3 irradiance = shGetIrradianceAt( worldNormal, lightProbe );
	return irradiance;
}
vec3 getAmbientLightIrradiance( const in vec3 ambientLightColor ) {
	vec3 irradiance = ambientLightColor;
	return irradiance;
}
float getDistanceAttenuation( const in float lightDistance, const in float cutoffDistance, const in float decayExponent ) {
	#if defined ( LEGACY_LIGHTS )
		if ( cutoffDistance > 0.0 && decayExponent > 0.0 ) {
			return pow( saturate( - lightDistance / cutoffDistance + 1.0 ), decayExponent );
		}
		return 1.0;
	#else
		float distanceFalloff = 1.0 / max( pow( lightDistance, decayExponent ), 0.01 );
		if ( cutoffDistance > 0.0 ) {
			distanceFalloff *= pow2( saturate( 1.0 - pow4( lightDistance / cutoffDistance ) ) );
		}
		return distanceFalloff;
	#endif
}
float getSpotAttenuation( const in float coneCosine, const in float penumbraCosine, const in float angleCosine ) {
	return smoothstep( coneCosine, penumbraCosine, angleCosine );
}
#if NUM_DIR_LIGHTS > 0
	struct DirectionalLight {
		vec3 direction;
		vec3 color;
	};
	uniform DirectionalLight directionalLights[ NUM_DIR_LIGHTS ];
	void getDirectionalLightInfo( const in DirectionalLight directionalLight, out IncidentLight light ) {
		light.color = directionalLight.color;
		light.direction = directionalLight.direction;
		light.visible = true;
	}
#endif
#if NUM_POINT_LIGHTS > 0
	struct PointLight {
		vec3 position;
		vec3 color;
		float distance;
		float decay;
	};
	uniform PointLight pointLights[ NUM_POINT_LIGHTS ];
	void getPointLightInfo( const in PointLight pointLight, const in vec3 geometryPosition, out IncidentLight light ) {
		vec3 lVector = pointLight.position - geometryPosition;
		light.direction = normalize( lVector );
		float lightDistance = length( lVector );
		light.color = pointLight.color;
		light.color *= getDistanceAttenuation( lightDistance, pointLight.distance, pointLight.decay );
		light.visible = ( light.color != vec3( 0.0 ) );
	}
#endif
#if NUM_SPOT_LIGHTS > 0
	struct SpotLight {
		vec3 position;
		vec3 direction;
		vec3 color;
		float distance;
		float decay;
		float coneCos;
		float penumbraCos;
	};
	uniform SpotLight spotLights[ NUM_SPOT_LIGHTS ];
	void getSpotLightInfo( const in SpotLight spotLight, const in vec3 geometryPosition, out IncidentLight light ) {
		vec3 lVector = spotLight.position - geometryPosition;
		light.direction = normalize( lVector );
		float angleCos = dot( light.direction, spotLight.direction );
		float spotAttenuation = getSpotAttenuation( spotLight.coneCos, spotLight.penumbraCos, angleCos );
		if ( spotAttenuation > 0.0 ) {
			float lightDistance = length( lVector );
			light.color = spotLight.color * spotAttenuation;
			light.color *= getDistanceAttenuation( lightDistance, spotLight.distance, spotLight.decay );
			light.visible = ( light.color != vec3( 0.0 ) );
		} else {
			light.color = vec3( 0.0 );
			light.visible = false;
		}
	}
#endif
#if NUM_RECT_AREA_LIGHTS > 0
	struct RectAreaLight {
		vec3 color;
		vec3 position;
		vec3 halfWidth;
		vec3 halfHeight;
	};
	uniform sampler2D ltc_1;	uniform sampler2D ltc_2;
	uniform RectAreaLight rectAreaLights[ NUM_RECT_AREA_LIGHTS ];
#endif
#if NUM_HEMI_LIGHTS > 0
	struct HemisphereLight {
		vec3 direction;
		vec3 skyColor;
		vec3 groundColor;
	};
	uniform HemisphereLight hemisphereLights[ NUM_HEMI_LIGHTS ];
	vec3 getHemisphereLightIrradiance( const in HemisphereLight hemiLight, const in vec3 normal ) {
		float dotNL = dot( normal, hemiLight.direction );
		float hemiDiffuseWeight = 0.5 * dotNL + 0.5;
		vec3 irradiance = mix( hemiLight.groundColor, hemiLight.skyColor, hemiDiffuseWeight );
		return irradiance;
	}
#endif`,zp=`#ifdef USE_ENVMAP
	vec3 getIBLIrradiance( const in vec3 normal ) {
		#ifdef ENVMAP_TYPE_CUBE_UV
			vec3 worldNormal = inverseTransformDirection( normal, viewMatrix );
			vec4 envMapColor = textureCubeUV( envMap, worldNormal, 1.0 );
			return PI * envMapColor.rgb * envMapIntensity;
		#else
			return vec3( 0.0 );
		#endif
	}
	vec3 getIBLRadiance( const in vec3 viewDir, const in vec3 normal, const in float roughness ) {
		#ifdef ENVMAP_TYPE_CUBE_UV
			vec3 reflectVec = reflect( - viewDir, normal );
			reflectVec = normalize( mix( reflectVec, normal, roughness * roughness) );
			reflectVec = inverseTransformDirection( reflectVec, viewMatrix );
			vec4 envMapColor = textureCubeUV( envMap, reflectVec, roughness );
			return envMapColor.rgb * envMapIntensity;
		#else
			return vec3( 0.0 );
		#endif
	}
	#ifdef USE_ANISOTROPY
		vec3 getIBLAnisotropyRadiance( const in vec3 viewDir, const in vec3 normal, const in float roughness, const in vec3 bitangent, const in float anisotropy ) {
			#ifdef ENVMAP_TYPE_CUBE_UV
				vec3 bentNormal = cross( bitangent, viewDir );
				bentNormal = normalize( cross( bentNormal, bitangent ) );
				bentNormal = normalize( mix( bentNormal, normal, pow2( pow2( 1.0 - anisotropy * ( 1.0 - roughness ) ) ) ) );
				return getIBLRadiance( viewDir, bentNormal, roughness );
			#else
				return vec3( 0.0 );
			#endif
		}
	#endif
#endif`,Vp=`ToonMaterial material;
material.diffuseColor = diffuseColor.rgb;`,Wp=`varying vec3 vViewPosition;
struct ToonMaterial {
	vec3 diffuseColor;
};
void RE_Direct_Toon( const in IncidentLight directLight, const in vec3 geometryPosition, const in vec3 geometryNormal, const in vec3 geometryViewDir, const in vec3 geometryClearcoatNormal, const in ToonMaterial material, inout ReflectedLight reflectedLight ) {
	vec3 irradiance = getGradientIrradiance( geometryNormal, directLight.direction ) * directLight.color;
	reflectedLight.directDiffuse += irradiance * BRDF_Lambert( material.diffuseColor );
}
void RE_IndirectDiffuse_Toon( const in vec3 irradiance, const in vec3 geometryPosition, const in vec3 geometryNormal, const in vec3 geometryViewDir, const in vec3 geometryClearcoatNormal, const in ToonMaterial material, inout ReflectedLight reflectedLight ) {
	reflectedLight.indirectDiffuse += irradiance * BRDF_Lambert( material.diffuseColor );
}
#define RE_Direct				RE_Direct_Toon
#define RE_IndirectDiffuse		RE_IndirectDiffuse_Toon`,qp=`BlinnPhongMaterial material;
material.diffuseColor = diffuseColor.rgb;
material.specularColor = specular;
material.specularShininess = shininess;
material.specularStrength = specularStrength;`,Xp=`varying vec3 vViewPosition;
struct BlinnPhongMaterial {
	vec3 diffuseColor;
	vec3 specularColor;
	float specularShininess;
	float specularStrength;
};
void RE_Direct_BlinnPhong( const in IncidentLight directLight, const in vec3 geometryPosition, const in vec3 geometryNormal, const in vec3 geometryViewDir, const in vec3 geometryClearcoatNormal, const in BlinnPhongMaterial material, inout ReflectedLight reflectedLight ) {
	float dotNL = saturate( dot( geometryNormal, directLight.direction ) );
	vec3 irradiance = dotNL * directLight.color;
	reflectedLight.directDiffuse += irradiance * BRDF_Lambert( material.diffuseColor );
	reflectedLight.directSpecular += irradiance * BRDF_BlinnPhong( directLight.direction, geometryViewDir, geometryNormal, material.specularColor, material.specularShininess ) * material.specularStrength;
}
void RE_IndirectDiffuse_BlinnPhong( const in vec3 irradiance, const in vec3 geometryPosition, const in vec3 geometryNormal, const in vec3 geometryViewDir, const in vec3 geometryClearcoatNormal, const in BlinnPhongMaterial material, inout ReflectedLight reflectedLight ) {
	reflectedLight.indirectDiffuse += irradiance * BRDF_Lambert( material.diffuseColor );
}
#define RE_Direct				RE_Direct_BlinnPhong
#define RE_IndirectDiffuse		RE_IndirectDiffuse_BlinnPhong`,Yp=`PhysicalMaterial material;
material.diffuseColor = diffuseColor.rgb * ( 1.0 - metalnessFactor );
vec3 dxy = max( abs( dFdx( nonPerturbedNormal ) ), abs( dFdy( nonPerturbedNormal ) ) );
float geometryRoughness = max( max( dxy.x, dxy.y ), dxy.z );
material.roughness = max( roughnessFactor, 0.0525 );material.roughness += geometryRoughness;
material.roughness = min( material.roughness, 1.0 );
#ifdef IOR
	material.ior = ior;
	#ifdef USE_SPECULAR
		float specularIntensityFactor = specularIntensity;
		vec3 specularColorFactor = specularColor;
		#ifdef USE_SPECULAR_COLORMAP
			specularColorFactor *= texture2D( specularColorMap, vSpecularColorMapUv ).rgb;
		#endif
		#ifdef USE_SPECULAR_INTENSITYMAP
			specularIntensityFactor *= texture2D( specularIntensityMap, vSpecularIntensityMapUv ).a;
		#endif
		material.specularF90 = mix( specularIntensityFactor, 1.0, metalnessFactor );
	#else
		float specularIntensityFactor = 1.0;
		vec3 specularColorFactor = vec3( 1.0 );
		material.specularF90 = 1.0;
	#endif
	material.specularColor = mix( min( pow2( ( material.ior - 1.0 ) / ( material.ior + 1.0 ) ) * specularColorFactor, vec3( 1.0 ) ) * specularIntensityFactor, diffuseColor.rgb, metalnessFactor );
#else
	material.specularColor = mix( vec3( 0.04 ), diffuseColor.rgb, metalnessFactor );
	material.specularF90 = 1.0;
#endif
#ifdef USE_CLEARCOAT
	material.clearcoat = clearcoat;
	material.clearcoatRoughness = clearcoatRoughness;
	material.clearcoatF0 = vec3( 0.04 );
	material.clearcoatF90 = 1.0;
	#ifdef USE_CLEARCOATMAP
		material.clearcoat *= texture2D( clearcoatMap, vClearcoatMapUv ).x;
	#endif
	#ifdef USE_CLEARCOAT_ROUGHNESSMAP
		material.clearcoatRoughness *= texture2D( clearcoatRoughnessMap, vClearcoatRoughnessMapUv ).y;
	#endif
	material.clearcoat = saturate( material.clearcoat );	material.clearcoatRoughness = max( material.clearcoatRoughness, 0.0525 );
	material.clearcoatRoughness += geometryRoughness;
	material.clearcoatRoughness = min( material.clearcoatRoughness, 1.0 );
#endif
#ifdef USE_IRIDESCENCE
	material.iridescence = iridescence;
	material.iridescenceIOR = iridescenceIOR;
	#ifdef USE_IRIDESCENCEMAP
		material.iridescence *= texture2D( iridescenceMap, vIridescenceMapUv ).r;
	#endif
	#ifdef USE_IRIDESCENCE_THICKNESSMAP
		material.iridescenceThickness = (iridescenceThicknessMaximum - iridescenceThicknessMinimum) * texture2D( iridescenceThicknessMap, vIridescenceThicknessMapUv ).g + iridescenceThicknessMinimum;
	#else
		material.iridescenceThickness = iridescenceThicknessMaximum;
	#endif
#endif
#ifdef USE_SHEEN
	material.sheenColor = sheenColor;
	#ifdef USE_SHEEN_COLORMAP
		material.sheenColor *= texture2D( sheenColorMap, vSheenColorMapUv ).rgb;
	#endif
	material.sheenRoughness = clamp( sheenRoughness, 0.07, 1.0 );
	#ifdef USE_SHEEN_ROUGHNESSMAP
		material.sheenRoughness *= texture2D( sheenRoughnessMap, vSheenRoughnessMapUv ).a;
	#endif
#endif
#ifdef USE_ANISOTROPY
	#ifdef USE_ANISOTROPYMAP
		mat2 anisotropyMat = mat2( anisotropyVector.x, anisotropyVector.y, - anisotropyVector.y, anisotropyVector.x );
		vec3 anisotropyPolar = texture2D( anisotropyMap, vAnisotropyMapUv ).rgb;
		vec2 anisotropyV = anisotropyMat * normalize( 2.0 * anisotropyPolar.rg - vec2( 1.0 ) ) * anisotropyPolar.b;
	#else
		vec2 anisotropyV = anisotropyVector;
	#endif
	material.anisotropy = length( anisotropyV );
	if( material.anisotropy == 0.0 ) {
		anisotropyV = vec2( 1.0, 0.0 );
	} else {
		anisotropyV /= material.anisotropy;
		material.anisotropy = saturate( material.anisotropy );
	}
	material.alphaT = mix( pow2( material.roughness ), 1.0, pow2( material.anisotropy ) );
	material.anisotropyT = tbn[ 0 ] * anisotropyV.x + tbn[ 1 ] * anisotropyV.y;
	material.anisotropyB = tbn[ 1 ] * anisotropyV.x - tbn[ 0 ] * anisotropyV.y;
#endif`,$p=`struct PhysicalMaterial {
	vec3 diffuseColor;
	float roughness;
	vec3 specularColor;
	float specularF90;
	#ifdef USE_CLEARCOAT
		float clearcoat;
		float clearcoatRoughness;
		vec3 clearcoatF0;
		float clearcoatF90;
	#endif
	#ifdef USE_IRIDESCENCE
		float iridescence;
		float iridescenceIOR;
		float iridescenceThickness;
		vec3 iridescenceFresnel;
		vec3 iridescenceF0;
	#endif
	#ifdef USE_SHEEN
		vec3 sheenColor;
		float sheenRoughness;
	#endif
	#ifdef IOR
		float ior;
	#endif
	#ifdef USE_TRANSMISSION
		float transmission;
		float transmissionAlpha;
		float thickness;
		float attenuationDistance;
		vec3 attenuationColor;
	#endif
	#ifdef USE_ANISOTROPY
		float anisotropy;
		float alphaT;
		vec3 anisotropyT;
		vec3 anisotropyB;
	#endif
};
vec3 clearcoatSpecularDirect = vec3( 0.0 );
vec3 clearcoatSpecularIndirect = vec3( 0.0 );
vec3 sheenSpecularDirect = vec3( 0.0 );
vec3 sheenSpecularIndirect = vec3(0.0 );
vec3 Schlick_to_F0( const in vec3 f, const in float f90, const in float dotVH ) {
    float x = clamp( 1.0 - dotVH, 0.0, 1.0 );
    float x2 = x * x;
    float x5 = clamp( x * x2 * x2, 0.0, 0.9999 );
    return ( f - vec3( f90 ) * x5 ) / ( 1.0 - x5 );
}
float V_GGX_SmithCorrelated( const in float alpha, const in float dotNL, const in float dotNV ) {
	float a2 = pow2( alpha );
	float gv = dotNL * sqrt( a2 + ( 1.0 - a2 ) * pow2( dotNV ) );
	float gl = dotNV * sqrt( a2 + ( 1.0 - a2 ) * pow2( dotNL ) );
	return 0.5 / max( gv + gl, EPSILON );
}
float D_GGX( const in float alpha, const in float dotNH ) {
	float a2 = pow2( alpha );
	float denom = pow2( dotNH ) * ( a2 - 1.0 ) + 1.0;
	return RECIPROCAL_PI * a2 / pow2( denom );
}
#ifdef USE_ANISOTROPY
	float V_GGX_SmithCorrelated_Anisotropic( const in float alphaT, const in float alphaB, const in float dotTV, const in float dotBV, const in float dotTL, const in float dotBL, const in float dotNV, const in float dotNL ) {
		float gv = dotNL * length( vec3( alphaT * dotTV, alphaB * dotBV, dotNV ) );
		float gl = dotNV * length( vec3( alphaT * dotTL, alphaB * dotBL, dotNL ) );
		float v = 0.5 / ( gv + gl );
		return saturate(v);
	}
	float D_GGX_Anisotropic( const in float alphaT, const in float alphaB, const in float dotNH, const in float dotTH, const in float dotBH ) {
		float a2 = alphaT * alphaB;
		highp vec3 v = vec3( alphaB * dotTH, alphaT * dotBH, a2 * dotNH );
		highp float v2 = dot( v, v );
		float w2 = a2 / v2;
		return RECIPROCAL_PI * a2 * pow2 ( w2 );
	}
#endif
#ifdef USE_CLEARCOAT
	vec3 BRDF_GGX_Clearcoat( const in vec3 lightDir, const in vec3 viewDir, const in vec3 normal, const in PhysicalMaterial material) {
		vec3 f0 = material.clearcoatF0;
		float f90 = material.clearcoatF90;
		float roughness = material.clearcoatRoughness;
		float alpha = pow2( roughness );
		vec3 halfDir = normalize( lightDir + viewDir );
		float dotNL = saturate( dot( normal, lightDir ) );
		float dotNV = saturate( dot( normal, viewDir ) );
		float dotNH = saturate( dot( normal, halfDir ) );
		float dotVH = saturate( dot( viewDir, halfDir ) );
		vec3 F = F_Schlick( f0, f90, dotVH );
		float V = V_GGX_SmithCorrelated( alpha, dotNL, dotNV );
		float D = D_GGX( alpha, dotNH );
		return F * ( V * D );
	}
#endif
vec3 BRDF_GGX( const in vec3 lightDir, const in vec3 viewDir, const in vec3 normal, const in PhysicalMaterial material ) {
	vec3 f0 = material.specularColor;
	float f90 = material.specularF90;
	float roughness = material.roughness;
	float alpha = pow2( roughness );
	vec3 halfDir = normalize( lightDir + viewDir );
	float dotNL = saturate( dot( normal, lightDir ) );
	float dotNV = saturate( dot( normal, viewDir ) );
	float dotNH = saturate( dot( normal, halfDir ) );
	float dotVH = saturate( dot( viewDir, halfDir ) );
	vec3 F = F_Schlick( f0, f90, dotVH );
	#ifdef USE_IRIDESCENCE
		F = mix( F, material.iridescenceFresnel, material.iridescence );
	#endif
	#ifdef USE_ANISOTROPY
		float dotTL = dot( material.anisotropyT, lightDir );
		float dotTV = dot( material.anisotropyT, viewDir );
		float dotTH = dot( material.anisotropyT, halfDir );
		float dotBL = dot( material.anisotropyB, lightDir );
		float dotBV = dot( material.anisotropyB, viewDir );
		float dotBH = dot( material.anisotropyB, halfDir );
		float V = V_GGX_SmithCorrelated_Anisotropic( material.alphaT, alpha, dotTV, dotBV, dotTL, dotBL, dotNV, dotNL );
		float D = D_GGX_Anisotropic( material.alphaT, alpha, dotNH, dotTH, dotBH );
	#else
		float V = V_GGX_SmithCorrelated( alpha, dotNL, dotNV );
		float D = D_GGX( alpha, dotNH );
	#endif
	return F * ( V * D );
}
vec2 LTC_Uv( const in vec3 N, const in vec3 V, const in float roughness ) {
	const float LUT_SIZE = 64.0;
	const float LUT_SCALE = ( LUT_SIZE - 1.0 ) / LUT_SIZE;
	const float LUT_BIAS = 0.5 / LUT_SIZE;
	float dotNV = saturate( dot( N, V ) );
	vec2 uv = vec2( roughness, sqrt( 1.0 - dotNV ) );
	uv = uv * LUT_SCALE + LUT_BIAS;
	return uv;
}
float LTC_ClippedSphereFormFactor( const in vec3 f ) {
	float l = length( f );
	return max( ( l * l + f.z ) / ( l + 1.0 ), 0.0 );
}
vec3 LTC_EdgeVectorFormFactor( const in vec3 v1, const in vec3 v2 ) {
	float x = dot( v1, v2 );
	float y = abs( x );
	float a = 0.8543985 + ( 0.4965155 + 0.0145206 * y ) * y;
	float b = 3.4175940 + ( 4.1616724 + y ) * y;
	float v = a / b;
	float theta_sintheta = ( x > 0.0 ) ? v : 0.5 * inversesqrt( max( 1.0 - x * x, 1e-7 ) ) - v;
	return cross( v1, v2 ) * theta_sintheta;
}
vec3 LTC_Evaluate( const in vec3 N, const in vec3 V, const in vec3 P, const in mat3 mInv, const in vec3 rectCoords[ 4 ] ) {
	vec3 v1 = rectCoords[ 1 ] - rectCoords[ 0 ];
	vec3 v2 = rectCoords[ 3 ] - rectCoords[ 0 ];
	vec3 lightNormal = cross( v1, v2 );
	if( dot( lightNormal, P - rectCoords[ 0 ] ) < 0.0 ) return vec3( 0.0 );
	vec3 T1, T2;
	T1 = normalize( V - N * dot( V, N ) );
	T2 = - cross( N, T1 );
	mat3 mat = mInv * transposeMat3( mat3( T1, T2, N ) );
	vec3 coords[ 4 ];
	coords[ 0 ] = mat * ( rectCoords[ 0 ] - P );
	coords[ 1 ] = mat * ( rectCoords[ 1 ] - P );
	coords[ 2 ] = mat * ( rectCoords[ 2 ] - P );
	coords[ 3 ] = mat * ( rectCoords[ 3 ] - P );
	coords[ 0 ] = normalize( coords[ 0 ] );
	coords[ 1 ] = normalize( coords[ 1 ] );
	coords[ 2 ] = normalize( coords[ 2 ] );
	coords[ 3 ] = normalize( coords[ 3 ] );
	vec3 vectorFormFactor = vec3( 0.0 );
	vectorFormFactor += LTC_EdgeVectorFormFactor( coords[ 0 ], coords[ 1 ] );
	vectorFormFactor += LTC_EdgeVectorFormFactor( coords[ 1 ], coords[ 2 ] );
	vectorFormFactor += LTC_EdgeVectorFormFactor( coords[ 2 ], coords[ 3 ] );
	vectorFormFactor += LTC_EdgeVectorFormFactor( coords[ 3 ], coords[ 0 ] );
	float result = LTC_ClippedSphereFormFactor( vectorFormFactor );
	return vec3( result );
}
#if defined( USE_SHEEN )
float D_Charlie( float roughness, float dotNH ) {
	float alpha = pow2( roughness );
	float invAlpha = 1.0 / alpha;
	float cos2h = dotNH * dotNH;
	float sin2h = max( 1.0 - cos2h, 0.0078125 );
	return ( 2.0 + invAlpha ) * pow( sin2h, invAlpha * 0.5 ) / ( 2.0 * PI );
}
float V_Neubelt( float dotNV, float dotNL ) {
	return saturate( 1.0 / ( 4.0 * ( dotNL + dotNV - dotNL * dotNV ) ) );
}
vec3 BRDF_Sheen( const in vec3 lightDir, const in vec3 viewDir, const in vec3 normal, vec3 sheenColor, const in float sheenRoughness ) {
	vec3 halfDir = normalize( lightDir + viewDir );
	float dotNL = saturate( dot( normal, lightDir ) );
	float dotNV = saturate( dot( normal, viewDir ) );
	float dotNH = saturate( dot( normal, halfDir ) );
	float D = D_Charlie( sheenRoughness, dotNH );
	float V = V_Neubelt( dotNV, dotNL );
	return sheenColor * ( D * V );
}
#endif
float IBLSheenBRDF( const in vec3 normal, const in vec3 viewDir, const in float roughness ) {
	float dotNV = saturate( dot( normal, viewDir ) );
	float r2 = roughness * roughness;
	float a = roughness < 0.25 ? -339.2 * r2 + 161.4 * roughness - 25.9 : -8.48 * r2 + 14.3 * roughness - 9.95;
	float b = roughness < 0.25 ? 44.0 * r2 - 23.7 * roughness + 3.26 : 1.97 * r2 - 3.27 * roughness + 0.72;
	float DG = exp( a * dotNV + b ) + ( roughness < 0.25 ? 0.0 : 0.1 * ( roughness - 0.25 ) );
	return saturate( DG * RECIPROCAL_PI );
}
vec2 DFGApprox( const in vec3 normal, const in vec3 viewDir, const in float roughness ) {
	float dotNV = saturate( dot( normal, viewDir ) );
	const vec4 c0 = vec4( - 1, - 0.0275, - 0.572, 0.022 );
	const vec4 c1 = vec4( 1, 0.0425, 1.04, - 0.04 );
	vec4 r = roughness * c0 + c1;
	float a004 = min( r.x * r.x, exp2( - 9.28 * dotNV ) ) * r.x + r.y;
	vec2 fab = vec2( - 1.04, 1.04 ) * a004 + r.zw;
	return fab;
}
vec3 EnvironmentBRDF( const in vec3 normal, const in vec3 viewDir, const in vec3 specularColor, const in float specularF90, const in float roughness ) {
	vec2 fab = DFGApprox( normal, viewDir, roughness );
	return specularColor * fab.x + specularF90 * fab.y;
}
#ifdef USE_IRIDESCENCE
void computeMultiscatteringIridescence( const in vec3 normal, const in vec3 viewDir, const in vec3 specularColor, const in float specularF90, const in float iridescence, const in vec3 iridescenceF0, const in float roughness, inout vec3 singleScatter, inout vec3 multiScatter ) {
#else
void computeMultiscattering( const in vec3 normal, const in vec3 viewDir, const in vec3 specularColor, const in float specularF90, const in float roughness, inout vec3 singleScatter, inout vec3 multiScatter ) {
#endif
	vec2 fab = DFGApprox( normal, viewDir, roughness );
	#ifdef USE_IRIDESCENCE
		vec3 Fr = mix( specularColor, iridescenceF0, iridescence );
	#else
		vec3 Fr = specularColor;
	#endif
	vec3 FssEss = Fr * fab.x + specularF90 * fab.y;
	float Ess = fab.x + fab.y;
	float Ems = 1.0 - Ess;
	vec3 Favg = Fr + ( 1.0 - Fr ) * 0.047619;	vec3 Fms = FssEss * Favg / ( 1.0 - Ems * Favg );
	singleScatter += FssEss;
	multiScatter += Fms * Ems;
}
#if NUM_RECT_AREA_LIGHTS > 0
	void RE_Direct_RectArea_Physical( const in RectAreaLight rectAreaLight, const in vec3 geometryPosition, const in vec3 geometryNormal, const in vec3 geometryViewDir, const in vec3 geometryClearcoatNormal, const in PhysicalMaterial material, inout ReflectedLight reflectedLight ) {
		vec3 normal = geometryNormal;
		vec3 viewDir = geometryViewDir;
		vec3 position = geometryPosition;
		vec3 lightPos = rectAreaLight.position;
		vec3 halfWidth = rectAreaLight.halfWidth;
		vec3 halfHeight = rectAreaLight.halfHeight;
		vec3 lightColor = rectAreaLight.color;
		float roughness = material.roughness;
		vec3 rectCoords[ 4 ];
		rectCoords[ 0 ] = lightPos + halfWidth - halfHeight;		rectCoords[ 1 ] = lightPos - halfWidth - halfHeight;
		rectCoords[ 2 ] = lightPos - halfWidth + halfHeight;
		rectCoords[ 3 ] = lightPos + halfWidth + halfHeight;
		vec2 uv = LTC_Uv( normal, viewDir, roughness );
		vec4 t1 = texture2D( ltc_1, uv );
		vec4 t2 = texture2D( ltc_2, uv );
		mat3 mInv = mat3(
			vec3( t1.x, 0, t1.y ),
			vec3(    0, 1,    0 ),
			vec3( t1.z, 0, t1.w )
		);
		vec3 fresnel = ( material.specularColor * t2.x + ( vec3( 1.0 ) - material.specularColor ) * t2.y );
		reflectedLight.directSpecular += lightColor * fresnel * LTC_Evaluate( normal, viewDir, position, mInv, rectCoords );
		reflectedLight.directDiffuse += lightColor * material.diffuseColor * LTC_Evaluate( normal, viewDir, position, mat3( 1.0 ), rectCoords );
	}
#endif
void RE_Direct_Physical( const in IncidentLight directLight, const in vec3 geometryPosition, const in vec3 geometryNormal, const in vec3 geometryViewDir, const in vec3 geometryClearcoatNormal, const in PhysicalMaterial material, inout ReflectedLight reflectedLight ) {
	float dotNL = saturate( dot( geometryNormal, directLight.direction ) );
	vec3 irradiance = dotNL * directLight.color;
	#ifdef USE_CLEARCOAT
		float dotNLcc = saturate( dot( geometryClearcoatNormal, directLight.direction ) );
		vec3 ccIrradiance = dotNLcc * directLight.color;
		clearcoatSpecularDirect += ccIrradiance * BRDF_GGX_Clearcoat( directLight.direction, geometryViewDir, geometryClearcoatNormal, material );
	#endif
	#ifdef USE_SHEEN
		sheenSpecularDirect += irradiance * BRDF_Sheen( directLight.direction, geometryViewDir, geometryNormal, material.sheenColor, material.sheenRoughness );
	#endif
	reflectedLight.directSpecular += irradiance * BRDF_GGX( directLight.direction, geometryViewDir, geometryNormal, material );
	reflectedLight.directDiffuse += irradiance * BRDF_Lambert( material.diffuseColor );
}
void RE_IndirectDiffuse_Physical( const in vec3 irradiance, const in vec3 geometryPosition, const in vec3 geometryNormal, const in vec3 geometryViewDir, const in vec3 geometryClearcoatNormal, const in PhysicalMaterial material, inout ReflectedLight reflectedLight ) {
	reflectedLight.indirectDiffuse += irradiance * BRDF_Lambert( material.diffuseColor );
}
void RE_IndirectSpecular_Physical( const in vec3 radiance, const in vec3 irradiance, const in vec3 clearcoatRadiance, const in vec3 geometryPosition, const in vec3 geometryNormal, const in vec3 geometryViewDir, const in vec3 geometryClearcoatNormal, const in PhysicalMaterial material, inout ReflectedLight reflectedLight) {
	#ifdef USE_CLEARCOAT
		clearcoatSpecularIndirect += clearcoatRadiance * EnvironmentBRDF( geometryClearcoatNormal, geometryViewDir, material.clearcoatF0, material.clearcoatF90, material.clearcoatRoughness );
	#endif
	#ifdef USE_SHEEN
		sheenSpecularIndirect += irradiance * material.sheenColor * IBLSheenBRDF( geometryNormal, geometryViewDir, material.sheenRoughness );
	#endif
	vec3 singleScattering = vec3( 0.0 );
	vec3 multiScattering = vec3( 0.0 );
	vec3 cosineWeightedIrradiance = irradiance * RECIPROCAL_PI;
	#ifdef USE_IRIDESCENCE
		computeMultiscatteringIridescence( geometryNormal, geometryViewDir, material.specularColor, material.specularF90, material.iridescence, material.iridescenceFresnel, material.roughness, singleScattering, multiScattering );
	#else
		computeMultiscattering( geometryNormal, geometryViewDir, material.specularColor, material.specularF90, material.roughness, singleScattering, multiScattering );
	#endif
	vec3 totalScattering = singleScattering + multiScattering;
	vec3 diffuse = material.diffuseColor * ( 1.0 - max( max( totalScattering.r, totalScattering.g ), totalScattering.b ) );
	reflectedLight.indirectSpecular += radiance * singleScattering;
	reflectedLight.indirectSpecular += multiScattering * cosineWeightedIrradiance;
	reflectedLight.indirectDiffuse += diffuse * cosineWeightedIrradiance;
}
#define RE_Direct				RE_Direct_Physical
#define RE_Direct_RectArea		RE_Direct_RectArea_Physical
#define RE_IndirectDiffuse		RE_IndirectDiffuse_Physical
#define RE_IndirectSpecular		RE_IndirectSpecular_Physical
float computeSpecularOcclusion( const in float dotNV, const in float ambientOcclusion, const in float roughness ) {
	return saturate( pow( dotNV + ambientOcclusion, exp2( - 16.0 * roughness - 1.0 ) ) - 1.0 + ambientOcclusion );
}`,jp=`
vec3 geometryPosition = - vViewPosition;
vec3 geometryNormal = normal;
vec3 geometryViewDir = ( isOrthographic ) ? vec3( 0, 0, 1 ) : normalize( vViewPosition );
vec3 geometryClearcoatNormal = vec3( 0.0 );
#ifdef USE_CLEARCOAT
	geometryClearcoatNormal = clearcoatNormal;
#endif
#ifdef USE_IRIDESCENCE
	float dotNVi = saturate( dot( normal, geometryViewDir ) );
	if ( material.iridescenceThickness == 0.0 ) {
		material.iridescence = 0.0;
	} else {
		material.iridescence = saturate( material.iridescence );
	}
	if ( material.iridescence > 0.0 ) {
		material.iridescenceFresnel = evalIridescence( 1.0, material.iridescenceIOR, dotNVi, material.iridescenceThickness, material.specularColor );
		material.iridescenceF0 = Schlick_to_F0( material.iridescenceFresnel, 1.0, dotNVi );
	}
#endif
IncidentLight directLight;
#if ( NUM_POINT_LIGHTS > 0 ) && defined( RE_Direct )
	PointLight pointLight;
	#if defined( USE_SHADOWMAP ) && NUM_POINT_LIGHT_SHADOWS > 0
	PointLightShadow pointLightShadow;
	#endif
	#pragma unroll_loop_start
	for ( int i = 0; i < NUM_POINT_LIGHTS; i ++ ) {
		pointLight = pointLights[ i ];
		getPointLightInfo( pointLight, geometryPosition, directLight );
		#if defined( USE_SHADOWMAP ) && ( UNROLLED_LOOP_INDEX < NUM_POINT_LIGHT_SHADOWS )
		pointLightShadow = pointLightShadows[ i ];
		directLight.color *= ( directLight.visible && receiveShadow ) ? getPointShadow( pointShadowMap[ i ], pointLightShadow.shadowMapSize, pointLightShadow.shadowBias, pointLightShadow.shadowRadius, vPointShadowCoord[ i ], pointLightShadow.shadowCameraNear, pointLightShadow.shadowCameraFar ) : 1.0;
		#endif
		RE_Direct( directLight, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight );
	}
	#pragma unroll_loop_end
#endif
#if ( NUM_SPOT_LIGHTS > 0 ) && defined( RE_Direct )
	SpotLight spotLight;
	vec4 spotColor;
	vec3 spotLightCoord;
	bool inSpotLightMap;
	#if defined( USE_SHADOWMAP ) && NUM_SPOT_LIGHT_SHADOWS > 0
	SpotLightShadow spotLightShadow;
	#endif
	#pragma unroll_loop_start
	for ( int i = 0; i < NUM_SPOT_LIGHTS; i ++ ) {
		spotLight = spotLights[ i ];
		getSpotLightInfo( spotLight, geometryPosition, directLight );
		#if ( UNROLLED_LOOP_INDEX < NUM_SPOT_LIGHT_SHADOWS_WITH_MAPS )
		#define SPOT_LIGHT_MAP_INDEX UNROLLED_LOOP_INDEX
		#elif ( UNROLLED_LOOP_INDEX < NUM_SPOT_LIGHT_SHADOWS )
		#define SPOT_LIGHT_MAP_INDEX NUM_SPOT_LIGHT_MAPS
		#else
		#define SPOT_LIGHT_MAP_INDEX ( UNROLLED_LOOP_INDEX - NUM_SPOT_LIGHT_SHADOWS + NUM_SPOT_LIGHT_SHADOWS_WITH_MAPS )
		#endif
		#if ( SPOT_LIGHT_MAP_INDEX < NUM_SPOT_LIGHT_MAPS )
			spotLightCoord = vSpotLightCoord[ i ].xyz / vSpotLightCoord[ i ].w;
			inSpotLightMap = all( lessThan( abs( spotLightCoord * 2. - 1. ), vec3( 1.0 ) ) );
			spotColor = texture2D( spotLightMap[ SPOT_LIGHT_MAP_INDEX ], spotLightCoord.xy );
			directLight.color = inSpotLightMap ? directLight.color * spotColor.rgb : directLight.color;
		#endif
		#undef SPOT_LIGHT_MAP_INDEX
		#if defined( USE_SHADOWMAP ) && ( UNROLLED_LOOP_INDEX < NUM_SPOT_LIGHT_SHADOWS )
		spotLightShadow = spotLightShadows[ i ];
		directLight.color *= ( directLight.visible && receiveShadow ) ? getShadow( spotShadowMap[ i ], spotLightShadow.shadowMapSize, spotLightShadow.shadowBias, spotLightShadow.shadowRadius, vSpotLightCoord[ i ] ) : 1.0;
		#endif
		RE_Direct( directLight, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight );
	}
	#pragma unroll_loop_end
#endif
#if ( NUM_DIR_LIGHTS > 0 ) && defined( RE_Direct )
	DirectionalLight directionalLight;
	#if defined( USE_SHADOWMAP ) && NUM_DIR_LIGHT_SHADOWS > 0
	DirectionalLightShadow directionalLightShadow;
	#endif
	#pragma unroll_loop_start
	for ( int i = 0; i < NUM_DIR_LIGHTS; i ++ ) {
		directionalLight = directionalLights[ i ];
		getDirectionalLightInfo( directionalLight, directLight );
		#if defined( USE_SHADOWMAP ) && ( UNROLLED_LOOP_INDEX < NUM_DIR_LIGHT_SHADOWS )
		directionalLightShadow = directionalLightShadows[ i ];
		directLight.color *= ( directLight.visible && receiveShadow ) ? getShadow( directionalShadowMap[ i ], directionalLightShadow.shadowMapSize, directionalLightShadow.shadowBias, directionalLightShadow.shadowRadius, vDirectionalShadowCoord[ i ] ) : 1.0;
		#endif
		RE_Direct( directLight, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight );
	}
	#pragma unroll_loop_end
#endif
#if ( NUM_RECT_AREA_LIGHTS > 0 ) && defined( RE_Direct_RectArea )
	RectAreaLight rectAreaLight;
	#pragma unroll_loop_start
	for ( int i = 0; i < NUM_RECT_AREA_LIGHTS; i ++ ) {
		rectAreaLight = rectAreaLights[ i ];
		RE_Direct_RectArea( rectAreaLight, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight );
	}
	#pragma unroll_loop_end
#endif
#if defined( RE_IndirectDiffuse )
	vec3 iblIrradiance = vec3( 0.0 );
	vec3 irradiance = getAmbientLightIrradiance( ambientLightColor );
	#if defined( USE_LIGHT_PROBES )
		irradiance += getLightProbeIrradiance( lightProbe, geometryNormal );
	#endif
	#if ( NUM_HEMI_LIGHTS > 0 )
		#pragma unroll_loop_start
		for ( int i = 0; i < NUM_HEMI_LIGHTS; i ++ ) {
			irradiance += getHemisphereLightIrradiance( hemisphereLights[ i ], geometryNormal );
		}
		#pragma unroll_loop_end
	#endif
#endif
#if defined( RE_IndirectSpecular )
	vec3 radiance = vec3( 0.0 );
	vec3 clearcoatRadiance = vec3( 0.0 );
#endif`,Kp=`#if defined( RE_IndirectDiffuse )
	#ifdef USE_LIGHTMAP
		vec4 lightMapTexel = texture2D( lightMap, vLightMapUv );
		vec3 lightMapIrradiance = lightMapTexel.rgb * lightMapIntensity;
		irradiance += lightMapIrradiance;
	#endif
	#if defined( USE_ENVMAP ) && defined( STANDARD ) && defined( ENVMAP_TYPE_CUBE_UV )
		iblIrradiance += getIBLIrradiance( geometryNormal );
	#endif
#endif
#if defined( USE_ENVMAP ) && defined( RE_IndirectSpecular )
	#ifdef USE_ANISOTROPY
		radiance += getIBLAnisotropyRadiance( geometryViewDir, geometryNormal, material.roughness, material.anisotropyB, material.anisotropy );
	#else
		radiance += getIBLRadiance( geometryViewDir, geometryNormal, material.roughness );
	#endif
	#ifdef USE_CLEARCOAT
		clearcoatRadiance += getIBLRadiance( geometryViewDir, geometryClearcoatNormal, material.clearcoatRoughness );
	#endif
#endif`,Jp=`#if defined( RE_IndirectDiffuse )
	RE_IndirectDiffuse( irradiance, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight );
#endif
#if defined( RE_IndirectSpecular )
	RE_IndirectSpecular( radiance, iblIrradiance, clearcoatRadiance, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight );
#endif`,Zp=`#if defined( USE_LOGDEPTHBUF ) && defined( USE_LOGDEPTHBUF_EXT )
	gl_FragDepthEXT = vIsPerspective == 0.0 ? gl_FragCoord.z : log2( vFragDepth ) * logDepthBufFC * 0.5;
#endif`,Qp=`#if defined( USE_LOGDEPTHBUF ) && defined( USE_LOGDEPTHBUF_EXT )
	uniform float logDepthBufFC;
	varying float vFragDepth;
	varying float vIsPerspective;
#endif`,ef=`#ifdef USE_LOGDEPTHBUF
	#ifdef USE_LOGDEPTHBUF_EXT
		varying float vFragDepth;
		varying float vIsPerspective;
	#else
		uniform float logDepthBufFC;
	#endif
#endif`,tf=`#ifdef USE_LOGDEPTHBUF
	#ifdef USE_LOGDEPTHBUF_EXT
		vFragDepth = 1.0 + gl_Position.w;
		vIsPerspective = float( isPerspectiveMatrix( projectionMatrix ) );
	#else
		if ( isPerspectiveMatrix( projectionMatrix ) ) {
			gl_Position.z = log2( max( EPSILON, gl_Position.w + 1.0 ) ) * logDepthBufFC - 1.0;
			gl_Position.z *= gl_Position.w;
		}
	#endif
#endif`,nf=`#ifdef USE_MAP
	vec4 sampledDiffuseColor = texture2D( map, vMapUv );
	#ifdef DECODE_VIDEO_TEXTURE
		sampledDiffuseColor = vec4( mix( pow( sampledDiffuseColor.rgb * 0.9478672986 + vec3( 0.0521327014 ), vec3( 2.4 ) ), sampledDiffuseColor.rgb * 0.0773993808, vec3( lessThanEqual( sampledDiffuseColor.rgb, vec3( 0.04045 ) ) ) ), sampledDiffuseColor.w );

	#endif
	diffuseColor *= sampledDiffuseColor;
#endif`,sf=`#ifdef USE_MAP
	uniform sampler2D map;
#endif`,rf=`#if defined( USE_MAP ) || defined( USE_ALPHAMAP )
	#if defined( USE_POINTS_UV )
		vec2 uv = vUv;
	#else
		vec2 uv = ( uvTransform * vec3( gl_PointCoord.x, 1.0 - gl_PointCoord.y, 1 ) ).xy;
	#endif
#endif
#ifdef USE_MAP
	diffuseColor *= texture2D( map, uv );
#endif
#ifdef USE_ALPHAMAP
	diffuseColor.a *= texture2D( alphaMap, uv ).g;
#endif`,af=`#if defined( USE_POINTS_UV )
	varying vec2 vUv;
#else
	#if defined( USE_MAP ) || defined( USE_ALPHAMAP )
		uniform mat3 uvTransform;
	#endif
#endif
#ifdef USE_MAP
	uniform sampler2D map;
#endif
#ifdef USE_ALPHAMAP
	uniform sampler2D alphaMap;
#endif`,of=`float metalnessFactor = metalness;
#ifdef USE_METALNESSMAP
	vec4 texelMetalness = texture2D( metalnessMap, vMetalnessMapUv );
	metalnessFactor *= texelMetalness.b;
#endif`,lf=`#ifdef USE_METALNESSMAP
	uniform sampler2D metalnessMap;
#endif`,df=`#if defined( USE_MORPHCOLORS ) && defined( MORPHTARGETS_TEXTURE )
	vColor *= morphTargetBaseInfluence;
	for ( int i = 0; i < MORPHTARGETS_COUNT; i ++ ) {
		#if defined( USE_COLOR_ALPHA )
			if ( morphTargetInfluences[ i ] != 0.0 ) vColor += getMorph( gl_VertexID, i, 2 ) * morphTargetInfluences[ i ];
		#elif defined( USE_COLOR )
			if ( morphTargetInfluences[ i ] != 0.0 ) vColor += getMorph( gl_VertexID, i, 2 ).rgb * morphTargetInfluences[ i ];
		#endif
	}
#endif`,cf=`#ifdef USE_MORPHNORMALS
	objectNormal *= morphTargetBaseInfluence;
	#ifdef MORPHTARGETS_TEXTURE
		for ( int i = 0; i < MORPHTARGETS_COUNT; i ++ ) {
			if ( morphTargetInfluences[ i ] != 0.0 ) objectNormal += getMorph( gl_VertexID, i, 1 ).xyz * morphTargetInfluences[ i ];
		}
	#else
		objectNormal += morphNormal0 * morphTargetInfluences[ 0 ];
		objectNormal += morphNormal1 * morphTargetInfluences[ 1 ];
		objectNormal += morphNormal2 * morphTargetInfluences[ 2 ];
		objectNormal += morphNormal3 * morphTargetInfluences[ 3 ];
	#endif
#endif`,uf=`#ifdef USE_MORPHTARGETS
	uniform float morphTargetBaseInfluence;
	#ifdef MORPHTARGETS_TEXTURE
		uniform float morphTargetInfluences[ MORPHTARGETS_COUNT ];
		uniform sampler2DArray morphTargetsTexture;
		uniform ivec2 morphTargetsTextureSize;
		vec4 getMorph( const in int vertexIndex, const in int morphTargetIndex, const in int offset ) {
			int texelIndex = vertexIndex * MORPHTARGETS_TEXTURE_STRIDE + offset;
			int y = texelIndex / morphTargetsTextureSize.x;
			int x = texelIndex - y * morphTargetsTextureSize.x;
			ivec3 morphUV = ivec3( x, y, morphTargetIndex );
			return texelFetch( morphTargetsTexture, morphUV, 0 );
		}
	#else
		#ifndef USE_MORPHNORMALS
			uniform float morphTargetInfluences[ 8 ];
		#else
			uniform float morphTargetInfluences[ 4 ];
		#endif
	#endif
#endif`,hf=`#ifdef USE_MORPHTARGETS
	transformed *= morphTargetBaseInfluence;
	#ifdef MORPHTARGETS_TEXTURE
		for ( int i = 0; i < MORPHTARGETS_COUNT; i ++ ) {
			if ( morphTargetInfluences[ i ] != 0.0 ) transformed += getMorph( gl_VertexID, i, 0 ).xyz * morphTargetInfluences[ i ];
		}
	#else
		transformed += morphTarget0 * morphTargetInfluences[ 0 ];
		transformed += morphTarget1 * morphTargetInfluences[ 1 ];
		transformed += morphTarget2 * morphTargetInfluences[ 2 ];
		transformed += morphTarget3 * morphTargetInfluences[ 3 ];
		#ifndef USE_MORPHNORMALS
			transformed += morphTarget4 * morphTargetInfluences[ 4 ];
			transformed += morphTarget5 * morphTargetInfluences[ 5 ];
			transformed += morphTarget6 * morphTargetInfluences[ 6 ];
			transformed += morphTarget7 * morphTargetInfluences[ 7 ];
		#endif
	#endif
#endif`,pf=`float faceDirection = gl_FrontFacing ? 1.0 : - 1.0;
#ifdef FLAT_SHADED
	vec3 fdx = dFdx( vViewPosition );
	vec3 fdy = dFdy( vViewPosition );
	vec3 normal = normalize( cross( fdx, fdy ) );
#else
	vec3 normal = normalize( vNormal );
	#ifdef DOUBLE_SIDED
		normal *= faceDirection;
	#endif
#endif
#if defined( USE_NORMALMAP_TANGENTSPACE ) || defined( USE_CLEARCOAT_NORMALMAP ) || defined( USE_ANISOTROPY )
	#ifdef USE_TANGENT
		mat3 tbn = mat3( normalize( vTangent ), normalize( vBitangent ), normal );
	#else
		mat3 tbn = getTangentFrame( - vViewPosition, normal,
		#if defined( USE_NORMALMAP )
			vNormalMapUv
		#elif defined( USE_CLEARCOAT_NORMALMAP )
			vClearcoatNormalMapUv
		#else
			vUv
		#endif
		);
	#endif
	#if defined( DOUBLE_SIDED ) && ! defined( FLAT_SHADED )
		tbn[0] *= faceDirection;
		tbn[1] *= faceDirection;
	#endif
#endif
#ifdef USE_CLEARCOAT_NORMALMAP
	#ifdef USE_TANGENT
		mat3 tbn2 = mat3( normalize( vTangent ), normalize( vBitangent ), normal );
	#else
		mat3 tbn2 = getTangentFrame( - vViewPosition, normal, vClearcoatNormalMapUv );
	#endif
	#if defined( DOUBLE_SIDED ) && ! defined( FLAT_SHADED )
		tbn2[0] *= faceDirection;
		tbn2[1] *= faceDirection;
	#endif
#endif
vec3 nonPerturbedNormal = normal;`,ff=`#ifdef USE_NORMALMAP_OBJECTSPACE
	normal = texture2D( normalMap, vNormalMapUv ).xyz * 2.0 - 1.0;
	#ifdef FLIP_SIDED
		normal = - normal;
	#endif
	#ifdef DOUBLE_SIDED
		normal = normal * faceDirection;
	#endif
	normal = normalize( normalMatrix * normal );
#elif defined( USE_NORMALMAP_TANGENTSPACE )
	vec3 mapN = texture2D( normalMap, vNormalMapUv ).xyz * 2.0 - 1.0;
	mapN.xy *= normalScale;
	normal = normalize( tbn * mapN );
#elif defined( USE_BUMPMAP )
	normal = perturbNormalArb( - vViewPosition, normal, dHdxy_fwd(), faceDirection );
#endif`,mf=`#ifndef FLAT_SHADED
	varying vec3 vNormal;
	#ifdef USE_TANGENT
		varying vec3 vTangent;
		varying vec3 vBitangent;
	#endif
#endif`,xf=`#ifndef FLAT_SHADED
	varying vec3 vNormal;
	#ifdef USE_TANGENT
		varying vec3 vTangent;
		varying vec3 vBitangent;
	#endif
#endif`,gf=`#ifndef FLAT_SHADED
	vNormal = normalize( transformedNormal );
	#ifdef USE_TANGENT
		vTangent = normalize( transformedTangent );
		vBitangent = normalize( cross( vNormal, vTangent ) * tangent.w );
	#endif
#endif`,yf=`#ifdef USE_NORMALMAP
	uniform sampler2D normalMap;
	uniform vec2 normalScale;
#endif
#ifdef USE_NORMALMAP_OBJECTSPACE
	uniform mat3 normalMatrix;
#endif
#if ! defined ( USE_TANGENT ) && ( defined ( USE_NORMALMAP_TANGENTSPACE ) || defined ( USE_CLEARCOAT_NORMALMAP ) || defined( USE_ANISOTROPY ) )
	mat3 getTangentFrame( vec3 eye_pos, vec3 surf_norm, vec2 uv ) {
		vec3 q0 = dFdx( eye_pos.xyz );
		vec3 q1 = dFdy( eye_pos.xyz );
		vec2 st0 = dFdx( uv.st );
		vec2 st1 = dFdy( uv.st );
		vec3 N = surf_norm;
		vec3 q1perp = cross( q1, N );
		vec3 q0perp = cross( N, q0 );
		vec3 T = q1perp * st0.x + q0perp * st1.x;
		vec3 B = q1perp * st0.y + q0perp * st1.y;
		float det = max( dot( T, T ), dot( B, B ) );
		float scale = ( det == 0.0 ) ? 0.0 : inversesqrt( det );
		return mat3( T * scale, B * scale, N );
	}
#endif`,Sf=`#ifdef USE_CLEARCOAT
	vec3 clearcoatNormal = nonPerturbedNormal;
#endif`,bf=`#ifdef USE_CLEARCOAT_NORMALMAP
	vec3 clearcoatMapN = texture2D( clearcoatNormalMap, vClearcoatNormalMapUv ).xyz * 2.0 - 1.0;
	clearcoatMapN.xy *= clearcoatNormalScale;
	clearcoatNormal = normalize( tbn2 * clearcoatMapN );
#endif`,Cf=`#ifdef USE_CLEARCOATMAP
	uniform sampler2D clearcoatMap;
#endif
#ifdef USE_CLEARCOAT_NORMALMAP
	uniform sampler2D clearcoatNormalMap;
	uniform vec2 clearcoatNormalScale;
#endif
#ifdef USE_CLEARCOAT_ROUGHNESSMAP
	uniform sampler2D clearcoatRoughnessMap;
#endif`,Ef=`#ifdef USE_IRIDESCENCEMAP
	uniform sampler2D iridescenceMap;
#endif
#ifdef USE_IRIDESCENCE_THICKNESSMAP
	uniform sampler2D iridescenceThicknessMap;
#endif`,vf=`#ifdef OPAQUE
diffuseColor.a = 1.0;
#endif
#ifdef USE_TRANSMISSION
diffuseColor.a *= material.transmissionAlpha;
#endif
gl_FragColor = vec4( outgoingLight, diffuseColor.a );`,_f=`vec3 packNormalToRGB( const in vec3 normal ) {
	return normalize( normal ) * 0.5 + 0.5;
}
vec3 unpackRGBToNormal( const in vec3 rgb ) {
	return 2.0 * rgb.xyz - 1.0;
}
const float PackUpscale = 256. / 255.;const float UnpackDownscale = 255. / 256.;
const vec3 PackFactors = vec3( 256. * 256. * 256., 256. * 256., 256. );
const vec4 UnpackFactors = UnpackDownscale / vec4( PackFactors, 1. );
const float ShiftRight8 = 1. / 256.;
vec4 packDepthToRGBA( const in float v ) {
	vec4 r = vec4( fract( v * PackFactors ), v );
	r.yzw -= r.xyz * ShiftRight8;	return r * PackUpscale;
}
float unpackRGBAToDepth( const in vec4 v ) {
	return dot( v, UnpackFactors );
}
vec2 packDepthToRG( in highp float v ) {
	return packDepthToRGBA( v ).yx;
}
float unpackRGToDepth( const in highp vec2 v ) {
	return unpackRGBAToDepth( vec4( v.xy, 0.0, 0.0 ) );
}
vec4 pack2HalfToRGBA( vec2 v ) {
	vec4 r = vec4( v.x, fract( v.x * 255.0 ), v.y, fract( v.y * 255.0 ) );
	return vec4( r.x - r.y / 255.0, r.y, r.z - r.w / 255.0, r.w );
}
vec2 unpackRGBATo2Half( vec4 v ) {
	return vec2( v.x + ( v.y / 255.0 ), v.z + ( v.w / 255.0 ) );
}
float viewZToOrthographicDepth( const in float viewZ, const in float near, const in float far ) {
	return ( viewZ + near ) / ( near - far );
}
float orthographicDepthToViewZ( const in float depth, const in float near, const in float far ) {
	return depth * ( near - far ) - near;
}
float viewZToPerspectiveDepth( const in float viewZ, const in float near, const in float far ) {
	return ( ( near + viewZ ) * far ) / ( ( far - near ) * viewZ );
}
float perspectiveDepthToViewZ( const in float depth, const in float near, const in float far ) {
	return ( near * far ) / ( ( far - near ) * depth - far );
}`,Mf=`#ifdef PREMULTIPLIED_ALPHA
	gl_FragColor.rgb *= gl_FragColor.a;
#endif`,Af=`vec4 mvPosition = vec4( transformed, 1.0 );
#ifdef USE_BATCHING
	mvPosition = batchingMatrix * mvPosition;
#endif
#ifdef USE_INSTANCING
	mvPosition = instanceMatrix * mvPosition;
#endif
mvPosition = modelViewMatrix * mvPosition;
gl_Position = projectionMatrix * mvPosition;`,wf=`#ifdef DITHERING
	gl_FragColor.rgb = dithering( gl_FragColor.rgb );
#endif`,Tf=`#ifdef DITHERING
	vec3 dithering( vec3 color ) {
		float grid_position = rand( gl_FragCoord.xy );
		vec3 dither_shift_RGB = vec3( 0.25 / 255.0, -0.25 / 255.0, 0.25 / 255.0 );
		dither_shift_RGB = mix( 2.0 * dither_shift_RGB, -2.0 * dither_shift_RGB, grid_position );
		return color + dither_shift_RGB;
	}
#endif`,Rf=`float roughnessFactor = roughness;
#ifdef USE_ROUGHNESSMAP
	vec4 texelRoughness = texture2D( roughnessMap, vRoughnessMapUv );
	roughnessFactor *= texelRoughness.g;
#endif`,Bf=`#ifdef USE_ROUGHNESSMAP
	uniform sampler2D roughnessMap;
#endif`,Df=`#if NUM_SPOT_LIGHT_COORDS > 0
	varying vec4 vSpotLightCoord[ NUM_SPOT_LIGHT_COORDS ];
#endif
#if NUM_SPOT_LIGHT_MAPS > 0
	uniform sampler2D spotLightMap[ NUM_SPOT_LIGHT_MAPS ];
#endif
#ifdef USE_SHADOWMAP
	#if NUM_DIR_LIGHT_SHADOWS > 0
		uniform sampler2D directionalShadowMap[ NUM_DIR_LIGHT_SHADOWS ];
		varying vec4 vDirectionalShadowCoord[ NUM_DIR_LIGHT_SHADOWS ];
		struct DirectionalLightShadow {
			float shadowBias;
			float shadowNormalBias;
			float shadowRadius;
			vec2 shadowMapSize;
		};
		uniform DirectionalLightShadow directionalLightShadows[ NUM_DIR_LIGHT_SHADOWS ];
	#endif
	#if NUM_SPOT_LIGHT_SHADOWS > 0
		uniform sampler2D spotShadowMap[ NUM_SPOT_LIGHT_SHADOWS ];
		struct SpotLightShadow {
			float shadowBias;
			float shadowNormalBias;
			float shadowRadius;
			vec2 shadowMapSize;
		};
		uniform SpotLightShadow spotLightShadows[ NUM_SPOT_LIGHT_SHADOWS ];
	#endif
	#if NUM_POINT_LIGHT_SHADOWS > 0
		uniform sampler2D pointShadowMap[ NUM_POINT_LIGHT_SHADOWS ];
		varying vec4 vPointShadowCoord[ NUM_POINT_LIGHT_SHADOWS ];
		struct PointLightShadow {
			float shadowBias;
			float shadowNormalBias;
			float shadowRadius;
			vec2 shadowMapSize;
			float shadowCameraNear;
			float shadowCameraFar;
		};
		uniform PointLightShadow pointLightShadows[ NUM_POINT_LIGHT_SHADOWS ];
	#endif
	float texture2DCompare( sampler2D depths, vec2 uv, float compare ) {
		return step( compare, unpackRGBAToDepth( texture2D( depths, uv ) ) );
	}
	vec2 texture2DDistribution( sampler2D shadow, vec2 uv ) {
		return unpackRGBATo2Half( texture2D( shadow, uv ) );
	}
	float VSMShadow (sampler2D shadow, vec2 uv, float compare ){
		float occlusion = 1.0;
		vec2 distribution = texture2DDistribution( shadow, uv );
		float hard_shadow = step( compare , distribution.x );
		if (hard_shadow != 1.0 ) {
			float distance = compare - distribution.x ;
			float variance = max( 0.00000, distribution.y * distribution.y );
			float softness_probability = variance / (variance + distance * distance );			softness_probability = clamp( ( softness_probability - 0.3 ) / ( 0.95 - 0.3 ), 0.0, 1.0 );			occlusion = clamp( max( hard_shadow, softness_probability ), 0.0, 1.0 );
		}
		return occlusion;
	}
	float getShadow( sampler2D shadowMap, vec2 shadowMapSize, float shadowBias, float shadowRadius, vec4 shadowCoord ) {
		float shadow = 1.0;
		shadowCoord.xyz /= shadowCoord.w;
		shadowCoord.z += shadowBias;
		bool inFrustum = shadowCoord.x >= 0.0 && shadowCoord.x <= 1.0 && shadowCoord.y >= 0.0 && shadowCoord.y <= 1.0;
		bool frustumTest = inFrustum && shadowCoord.z <= 1.0;
		if ( frustumTest ) {
		#if defined( SHADOWMAP_TYPE_PCF )
			vec2 texelSize = vec2( 1.0 ) / shadowMapSize;
			float dx0 = - texelSize.x * shadowRadius;
			float dy0 = - texelSize.y * shadowRadius;
			float dx1 = + texelSize.x * shadowRadius;
			float dy1 = + texelSize.y * shadowRadius;
			float dx2 = dx0 / 2.0;
			float dy2 = dy0 / 2.0;
			float dx3 = dx1 / 2.0;
			float dy3 = dy1 / 2.0;
			shadow = (
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( dx0, dy0 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( 0.0, dy0 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( dx1, dy0 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( dx2, dy2 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( 0.0, dy2 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( dx3, dy2 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( dx0, 0.0 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( dx2, 0.0 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy, shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( dx3, 0.0 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( dx1, 0.0 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( dx2, dy3 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( 0.0, dy3 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( dx3, dy3 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( dx0, dy1 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( 0.0, dy1 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, shadowCoord.xy + vec2( dx1, dy1 ), shadowCoord.z )
			) * ( 1.0 / 17.0 );
		#elif defined( SHADOWMAP_TYPE_PCF_SOFT )
			vec2 texelSize = vec2( 1.0 ) / shadowMapSize;
			float dx = texelSize.x;
			float dy = texelSize.y;
			vec2 uv = shadowCoord.xy;
			vec2 f = fract( uv * shadowMapSize + 0.5 );
			uv -= f * texelSize;
			shadow = (
				texture2DCompare( shadowMap, uv, shadowCoord.z ) +
				texture2DCompare( shadowMap, uv + vec2( dx, 0.0 ), shadowCoord.z ) +
				texture2DCompare( shadowMap, uv + vec2( 0.0, dy ), shadowCoord.z ) +
				texture2DCompare( shadowMap, uv + texelSize, shadowCoord.z ) +
				mix( texture2DCompare( shadowMap, uv + vec2( -dx, 0.0 ), shadowCoord.z ),
					 texture2DCompare( shadowMap, uv + vec2( 2.0 * dx, 0.0 ), shadowCoord.z ),
					 f.x ) +
				mix( texture2DCompare( shadowMap, uv + vec2( -dx, dy ), shadowCoord.z ),
					 texture2DCompare( shadowMap, uv + vec2( 2.0 * dx, dy ), shadowCoord.z ),
					 f.x ) +
				mix( texture2DCompare( shadowMap, uv + vec2( 0.0, -dy ), shadowCoord.z ),
					 texture2DCompare( shadowMap, uv + vec2( 0.0, 2.0 * dy ), shadowCoord.z ),
					 f.y ) +
				mix( texture2DCompare( shadowMap, uv + vec2( dx, -dy ), shadowCoord.z ),
					 texture2DCompare( shadowMap, uv + vec2( dx, 2.0 * dy ), shadowCoord.z ),
					 f.y ) +
				mix( mix( texture2DCompare( shadowMap, uv + vec2( -dx, -dy ), shadowCoord.z ),
						  texture2DCompare( shadowMap, uv + vec2( 2.0 * dx, -dy ), shadowCoord.z ),
						  f.x ),
					 mix( texture2DCompare( shadowMap, uv + vec2( -dx, 2.0 * dy ), shadowCoord.z ),
						  texture2DCompare( shadowMap, uv + vec2( 2.0 * dx, 2.0 * dy ), shadowCoord.z ),
						  f.x ),
					 f.y )
			) * ( 1.0 / 9.0 );
		#elif defined( SHADOWMAP_TYPE_VSM )
			shadow = VSMShadow( shadowMap, shadowCoord.xy, shadowCoord.z );
		#else
			shadow = texture2DCompare( shadowMap, shadowCoord.xy, shadowCoord.z );
		#endif
		}
		return shadow;
	}
	vec2 cubeToUV( vec3 v, float texelSizeY ) {
		vec3 absV = abs( v );
		float scaleToCube = 1.0 / max( absV.x, max( absV.y, absV.z ) );
		absV *= scaleToCube;
		v *= scaleToCube * ( 1.0 - 2.0 * texelSizeY );
		vec2 planar = v.xy;
		float almostATexel = 1.5 * texelSizeY;
		float almostOne = 1.0 - almostATexel;
		if ( absV.z >= almostOne ) {
			if ( v.z > 0.0 )
				planar.x = 4.0 - v.x;
		} else if ( absV.x >= almostOne ) {
			float signX = sign( v.x );
			planar.x = v.z * signX + 2.0 * signX;
		} else if ( absV.y >= almostOne ) {
			float signY = sign( v.y );
			planar.x = v.x + 2.0 * signY + 2.0;
			planar.y = v.z * signY - 2.0;
		}
		return vec2( 0.125, 0.25 ) * planar + vec2( 0.375, 0.75 );
	}
	float getPointShadow( sampler2D shadowMap, vec2 shadowMapSize, float shadowBias, float shadowRadius, vec4 shadowCoord, float shadowCameraNear, float shadowCameraFar ) {
		vec2 texelSize = vec2( 1.0 ) / ( shadowMapSize * vec2( 4.0, 2.0 ) );
		vec3 lightToPosition = shadowCoord.xyz;
		float dp = ( length( lightToPosition ) - shadowCameraNear ) / ( shadowCameraFar - shadowCameraNear );		dp += shadowBias;
		vec3 bd3D = normalize( lightToPosition );
		#if defined( SHADOWMAP_TYPE_PCF ) || defined( SHADOWMAP_TYPE_PCF_SOFT ) || defined( SHADOWMAP_TYPE_VSM )
			vec2 offset = vec2( - 1, 1 ) * shadowRadius * texelSize.y;
			return (
				texture2DCompare( shadowMap, cubeToUV( bd3D + offset.xyy, texelSize.y ), dp ) +
				texture2DCompare( shadowMap, cubeToUV( bd3D + offset.yyy, texelSize.y ), dp ) +
				texture2DCompare( shadowMap, cubeToUV( bd3D + offset.xyx, texelSize.y ), dp ) +
				texture2DCompare( shadowMap, cubeToUV( bd3D + offset.yyx, texelSize.y ), dp ) +
				texture2DCompare( shadowMap, cubeToUV( bd3D, texelSize.y ), dp ) +
				texture2DCompare( shadowMap, cubeToUV( bd3D + offset.xxy, texelSize.y ), dp ) +
				texture2DCompare( shadowMap, cubeToUV( bd3D + offset.yxy, texelSize.y ), dp ) +
				texture2DCompare( shadowMap, cubeToUV( bd3D + offset.xxx, texelSize.y ), dp ) +
				texture2DCompare( shadowMap, cubeToUV( bd3D + offset.yxx, texelSize.y ), dp )
			) * ( 1.0 / 9.0 );
		#else
			return texture2DCompare( shadowMap, cubeToUV( bd3D, texelSize.y ), dp );
		#endif
	}
#endif`,Lf=`#if NUM_SPOT_LIGHT_COORDS > 0
	uniform mat4 spotLightMatrix[ NUM_SPOT_LIGHT_COORDS ];
	varying vec4 vSpotLightCoord[ NUM_SPOT_LIGHT_COORDS ];
#endif
#ifdef USE_SHADOWMAP
	#if NUM_DIR_LIGHT_SHADOWS > 0
		uniform mat4 directionalShadowMatrix[ NUM_DIR_LIGHT_SHADOWS ];
		varying vec4 vDirectionalShadowCoord[ NUM_DIR_LIGHT_SHADOWS ];
		struct DirectionalLightShadow {
			float shadowBias;
			float shadowNormalBias;
			float shadowRadius;
			vec2 shadowMapSize;
		};
		uniform DirectionalLightShadow directionalLightShadows[ NUM_DIR_LIGHT_SHADOWS ];
	#endif
	#if NUM_SPOT_LIGHT_SHADOWS > 0
		struct SpotLightShadow {
			float shadowBias;
			float shadowNormalBias;
			float shadowRadius;
			vec2 shadowMapSize;
		};
		uniform SpotLightShadow spotLightShadows[ NUM_SPOT_LIGHT_SHADOWS ];
	#endif
	#if NUM_POINT_LIGHT_SHADOWS > 0
		uniform mat4 pointShadowMatrix[ NUM_POINT_LIGHT_SHADOWS ];
		varying vec4 vPointShadowCoord[ NUM_POINT_LIGHT_SHADOWS ];
		struct PointLightShadow {
			float shadowBias;
			float shadowNormalBias;
			float shadowRadius;
			vec2 shadowMapSize;
			float shadowCameraNear;
			float shadowCameraFar;
		};
		uniform PointLightShadow pointLightShadows[ NUM_POINT_LIGHT_SHADOWS ];
	#endif
#endif`,If=`#if ( defined( USE_SHADOWMAP ) && ( NUM_DIR_LIGHT_SHADOWS > 0 || NUM_POINT_LIGHT_SHADOWS > 0 ) ) || ( NUM_SPOT_LIGHT_COORDS > 0 )
	vec3 shadowWorldNormal = inverseTransformDirection( transformedNormal, viewMatrix );
	vec4 shadowWorldPosition;
#endif
#if defined( USE_SHADOWMAP )
	#if NUM_DIR_LIGHT_SHADOWS > 0
		#pragma unroll_loop_start
		for ( int i = 0; i < NUM_DIR_LIGHT_SHADOWS; i ++ ) {
			shadowWorldPosition = worldPosition + vec4( shadowWorldNormal * directionalLightShadows[ i ].shadowNormalBias, 0 );
			vDirectionalShadowCoord[ i ] = directionalShadowMatrix[ i ] * shadowWorldPosition;
		}
		#pragma unroll_loop_end
	#endif
	#if NUM_POINT_LIGHT_SHADOWS > 0
		#pragma unroll_loop_start
		for ( int i = 0; i < NUM_POINT_LIGHT_SHADOWS; i ++ ) {
			shadowWorldPosition = worldPosition + vec4( shadowWorldNormal * pointLightShadows[ i ].shadowNormalBias, 0 );
			vPointShadowCoord[ i ] = pointShadowMatrix[ i ] * shadowWorldPosition;
		}
		#pragma unroll_loop_end
	#endif
#endif
#if NUM_SPOT_LIGHT_COORDS > 0
	#pragma unroll_loop_start
	for ( int i = 0; i < NUM_SPOT_LIGHT_COORDS; i ++ ) {
		shadowWorldPosition = worldPosition;
		#if ( defined( USE_SHADOWMAP ) && UNROLLED_LOOP_INDEX < NUM_SPOT_LIGHT_SHADOWS )
			shadowWorldPosition.xyz += shadowWorldNormal * spotLightShadows[ i ].shadowNormalBias;
		#endif
		vSpotLightCoord[ i ] = spotLightMatrix[ i ] * shadowWorldPosition;
	}
	#pragma unroll_loop_end
#endif`,Pf=`float getShadowMask() {
	float shadow = 1.0;
	#ifdef USE_SHADOWMAP
	#if NUM_DIR_LIGHT_SHADOWS > 0
	DirectionalLightShadow directionalLight;
	#pragma unroll_loop_start
	for ( int i = 0; i < NUM_DIR_LIGHT_SHADOWS; i ++ ) {
		directionalLight = directionalLightShadows[ i ];
		shadow *= receiveShadow ? getShadow( directionalShadowMap[ i ], directionalLight.shadowMapSize, directionalLight.shadowBias, directionalLight.shadowRadius, vDirectionalShadowCoord[ i ] ) : 1.0;
	}
	#pragma unroll_loop_end
	#endif
	#if NUM_SPOT_LIGHT_SHADOWS > 0
	SpotLightShadow spotLight;
	#pragma unroll_loop_start
	for ( int i = 0; i < NUM_SPOT_LIGHT_SHADOWS; i ++ ) {
		spotLight = spotLightShadows[ i ];
		shadow *= receiveShadow ? getShadow( spotShadowMap[ i ], spotLight.shadowMapSize, spotLight.shadowBias, spotLight.shadowRadius, vSpotLightCoord[ i ] ) : 1.0;
	}
	#pragma unroll_loop_end
	#endif
	#if NUM_POINT_LIGHT_SHADOWS > 0
	PointLightShadow pointLight;
	#pragma unroll_loop_start
	for ( int i = 0; i < NUM_POINT_LIGHT_SHADOWS; i ++ ) {
		pointLight = pointLightShadows[ i ];
		shadow *= receiveShadow ? getPointShadow( pointShadowMap[ i ], pointLight.shadowMapSize, pointLight.shadowBias, pointLight.shadowRadius, vPointShadowCoord[ i ], pointLight.shadowCameraNear, pointLight.shadowCameraFar ) : 1.0;
	}
	#pragma unroll_loop_end
	#endif
	#endif
	return shadow;
}`,Ff=`#ifdef USE_SKINNING
	mat4 boneMatX = getBoneMatrix( skinIndex.x );
	mat4 boneMatY = getBoneMatrix( skinIndex.y );
	mat4 boneMatZ = getBoneMatrix( skinIndex.z );
	mat4 boneMatW = getBoneMatrix( skinIndex.w );
#endif`,Nf=`#ifdef USE_SKINNING
	uniform mat4 bindMatrix;
	uniform mat4 bindMatrixInverse;
	uniform highp sampler2D boneTexture;
	mat4 getBoneMatrix( const in float i ) {
		int size = textureSize( boneTexture, 0 ).x;
		int j = int( i ) * 4;
		int x = j % size;
		int y = j / size;
		vec4 v1 = texelFetch( boneTexture, ivec2( x, y ), 0 );
		vec4 v2 = texelFetch( boneTexture, ivec2( x + 1, y ), 0 );
		vec4 v3 = texelFetch( boneTexture, ivec2( x + 2, y ), 0 );
		vec4 v4 = texelFetch( boneTexture, ivec2( x + 3, y ), 0 );
		return mat4( v1, v2, v3, v4 );
	}
#endif`,Uf=`#ifdef USE_SKINNING
	vec4 skinVertex = bindMatrix * vec4( transformed, 1.0 );
	vec4 skinned = vec4( 0.0 );
	skinned += boneMatX * skinVertex * skinWeight.x;
	skinned += boneMatY * skinVertex * skinWeight.y;
	skinned += boneMatZ * skinVertex * skinWeight.z;
	skinned += boneMatW * skinVertex * skinWeight.w;
	transformed = ( bindMatrixInverse * skinned ).xyz;
#endif`,Of=`#ifdef USE_SKINNING
	mat4 skinMatrix = mat4( 0.0 );
	skinMatrix += skinWeight.x * boneMatX;
	skinMatrix += skinWeight.y * boneMatY;
	skinMatrix += skinWeight.z * boneMatZ;
	skinMatrix += skinWeight.w * boneMatW;
	skinMatrix = bindMatrixInverse * skinMatrix * bindMatrix;
	objectNormal = vec4( skinMatrix * vec4( objectNormal, 0.0 ) ).xyz;
	#ifdef USE_TANGENT
		objectTangent = vec4( skinMatrix * vec4( objectTangent, 0.0 ) ).xyz;
	#endif
#endif`,kf=`float specularStrength;
#ifdef USE_SPECULARMAP
	vec4 texelSpecular = texture2D( specularMap, vSpecularMapUv );
	specularStrength = texelSpecular.r;
#else
	specularStrength = 1.0;
#endif`,Hf=`#ifdef USE_SPECULARMAP
	uniform sampler2D specularMap;
#endif`,Gf=`#if defined( TONE_MAPPING )
	gl_FragColor.rgb = toneMapping( gl_FragColor.rgb );
#endif`,zf=`#ifndef saturate
#define saturate( a ) clamp( a, 0.0, 1.0 )
#endif
uniform float toneMappingExposure;
vec3 LinearToneMapping( vec3 color ) {
	return saturate( toneMappingExposure * color );
}
vec3 ReinhardToneMapping( vec3 color ) {
	color *= toneMappingExposure;
	return saturate( color / ( vec3( 1.0 ) + color ) );
}
vec3 OptimizedCineonToneMapping( vec3 color ) {
	color *= toneMappingExposure;
	color = max( vec3( 0.0 ), color - 0.004 );
	return pow( ( color * ( 6.2 * color + 0.5 ) ) / ( color * ( 6.2 * color + 1.7 ) + 0.06 ), vec3( 2.2 ) );
}
vec3 RRTAndODTFit( vec3 v ) {
	vec3 a = v * ( v + 0.0245786 ) - 0.000090537;
	vec3 b = v * ( 0.983729 * v + 0.4329510 ) + 0.238081;
	return a / b;
}
vec3 ACESFilmicToneMapping( vec3 color ) {
	const mat3 ACESInputMat = mat3(
		vec3( 0.59719, 0.07600, 0.02840 ),		vec3( 0.35458, 0.90834, 0.13383 ),
		vec3( 0.04823, 0.01566, 0.83777 )
	);
	const mat3 ACESOutputMat = mat3(
		vec3(  1.60475, -0.10208, -0.00327 ),		vec3( -0.53108,  1.10813, -0.07276 ),
		vec3( -0.07367, -0.00605,  1.07602 )
	);
	color *= toneMappingExposure / 0.6;
	color = ACESInputMat * color;
	color = RRTAndODTFit( color );
	color = ACESOutputMat * color;
	return saturate( color );
}
const mat3 LINEAR_REC2020_TO_LINEAR_SRGB = mat3(
	vec3( 1.6605, - 0.1246, - 0.0182 ),
	vec3( - 0.5876, 1.1329, - 0.1006 ),
	vec3( - 0.0728, - 0.0083, 1.1187 )
);
const mat3 LINEAR_SRGB_TO_LINEAR_REC2020 = mat3(
	vec3( 0.6274, 0.0691, 0.0164 ),
	vec3( 0.3293, 0.9195, 0.0880 ),
	vec3( 0.0433, 0.0113, 0.8956 )
);
vec3 agxDefaultContrastApprox( vec3 x ) {
	vec3 x2 = x * x;
	vec3 x4 = x2 * x2;
	return + 15.5 * x4 * x2
		- 40.14 * x4 * x
		+ 31.96 * x4
		- 6.868 * x2 * x
		+ 0.4298 * x2
		+ 0.1191 * x
		- 0.00232;
}
vec3 AgXToneMapping( vec3 color ) {
	const mat3 AgXInsetMatrix = mat3(
		vec3( 0.856627153315983, 0.137318972929847, 0.11189821299995 ),
		vec3( 0.0951212405381588, 0.761241990602591, 0.0767994186031903 ),
		vec3( 0.0482516061458583, 0.101439036467562, 0.811302368396859 )
	);
	const mat3 AgXOutsetMatrix = mat3(
		vec3( 1.1271005818144368, - 0.1413297634984383, - 0.14132976349843826 ),
		vec3( - 0.11060664309660323, 1.157823702216272, - 0.11060664309660294 ),
		vec3( - 0.016493938717834573, - 0.016493938717834257, 1.2519364065950405 )
	);
	const float AgxMinEv = - 12.47393;	const float AgxMaxEv = 4.026069;
	color = LINEAR_SRGB_TO_LINEAR_REC2020 * color;
	color *= toneMappingExposure;
	color = AgXInsetMatrix * color;
	color = max( color, 1e-10 );	color = log2( color );
	color = ( color - AgxMinEv ) / ( AgxMaxEv - AgxMinEv );
	color = clamp( color, 0.0, 1.0 );
	color = agxDefaultContrastApprox( color );
	color = AgXOutsetMatrix * color;
	color = pow( max( vec3( 0.0 ), color ), vec3( 2.2 ) );
	color = LINEAR_REC2020_TO_LINEAR_SRGB * color;
	return color;
}
vec3 CustomToneMapping( vec3 color ) { return color; }`,Vf=`#ifdef USE_TRANSMISSION
	material.transmission = transmission;
	material.transmissionAlpha = 1.0;
	material.thickness = thickness;
	material.attenuationDistance = attenuationDistance;
	material.attenuationColor = attenuationColor;
	#ifdef USE_TRANSMISSIONMAP
		material.transmission *= texture2D( transmissionMap, vTransmissionMapUv ).r;
	#endif
	#ifdef USE_THICKNESSMAP
		material.thickness *= texture2D( thicknessMap, vThicknessMapUv ).g;
	#endif
	vec3 pos = vWorldPosition;
	vec3 v = normalize( cameraPosition - pos );
	vec3 n = inverseTransformDirection( normal, viewMatrix );
	vec4 transmitted = getIBLVolumeRefraction(
		n, v, material.roughness, material.diffuseColor, material.specularColor, material.specularF90,
		pos, modelMatrix, viewMatrix, projectionMatrix, material.ior, material.thickness,
		material.attenuationColor, material.attenuationDistance );
	material.transmissionAlpha = mix( material.transmissionAlpha, transmitted.a, material.transmission );
	totalDiffuse = mix( totalDiffuse, transmitted.rgb, material.transmission );
#endif`,Wf=`#ifdef USE_TRANSMISSION
	uniform float transmission;
	uniform float thickness;
	uniform float attenuationDistance;
	uniform vec3 attenuationColor;
	#ifdef USE_TRANSMISSIONMAP
		uniform sampler2D transmissionMap;
	#endif
	#ifdef USE_THICKNESSMAP
		uniform sampler2D thicknessMap;
	#endif
	uniform vec2 transmissionSamplerSize;
	uniform sampler2D transmissionSamplerMap;
	uniform mat4 modelMatrix;
	uniform mat4 projectionMatrix;
	varying vec3 vWorldPosition;
	float w0( float a ) {
		return ( 1.0 / 6.0 ) * ( a * ( a * ( - a + 3.0 ) - 3.0 ) + 1.0 );
	}
	float w1( float a ) {
		return ( 1.0 / 6.0 ) * ( a *  a * ( 3.0 * a - 6.0 ) + 4.0 );
	}
	float w2( float a ){
		return ( 1.0 / 6.0 ) * ( a * ( a * ( - 3.0 * a + 3.0 ) + 3.0 ) + 1.0 );
	}
	float w3( float a ) {
		return ( 1.0 / 6.0 ) * ( a * a * a );
	}
	float g0( float a ) {
		return w0( a ) + w1( a );
	}
	float g1( float a ) {
		return w2( a ) + w3( a );
	}
	float h0( float a ) {
		return - 1.0 + w1( a ) / ( w0( a ) + w1( a ) );
	}
	float h1( float a ) {
		return 1.0 + w3( a ) / ( w2( a ) + w3( a ) );
	}
	vec4 bicubic( sampler2D tex, vec2 uv, vec4 texelSize, float lod ) {
		uv = uv * texelSize.zw + 0.5;
		vec2 iuv = floor( uv );
		vec2 fuv = fract( uv );
		float g0x = g0( fuv.x );
		float g1x = g1( fuv.x );
		float h0x = h0( fuv.x );
		float h1x = h1( fuv.x );
		float h0y = h0( fuv.y );
		float h1y = h1( fuv.y );
		vec2 p0 = ( vec2( iuv.x + h0x, iuv.y + h0y ) - 0.5 ) * texelSize.xy;
		vec2 p1 = ( vec2( iuv.x + h1x, iuv.y + h0y ) - 0.5 ) * texelSize.xy;
		vec2 p2 = ( vec2( iuv.x + h0x, iuv.y + h1y ) - 0.5 ) * texelSize.xy;
		vec2 p3 = ( vec2( iuv.x + h1x, iuv.y + h1y ) - 0.5 ) * texelSize.xy;
		return g0( fuv.y ) * ( g0x * textureLod( tex, p0, lod ) + g1x * textureLod( tex, p1, lod ) ) +
			g1( fuv.y ) * ( g0x * textureLod( tex, p2, lod ) + g1x * textureLod( tex, p3, lod ) );
	}
	vec4 textureBicubic( sampler2D sampler, vec2 uv, float lod ) {
		vec2 fLodSize = vec2( textureSize( sampler, int( lod ) ) );
		vec2 cLodSize = vec2( textureSize( sampler, int( lod + 1.0 ) ) );
		vec2 fLodSizeInv = 1.0 / fLodSize;
		vec2 cLodSizeInv = 1.0 / cLodSize;
		vec4 fSample = bicubic( sampler, uv, vec4( fLodSizeInv, fLodSize ), floor( lod ) );
		vec4 cSample = bicubic( sampler, uv, vec4( cLodSizeInv, cLodSize ), ceil( lod ) );
		return mix( fSample, cSample, fract( lod ) );
	}
	vec3 getVolumeTransmissionRay( const in vec3 n, const in vec3 v, const in float thickness, const in float ior, const in mat4 modelMatrix ) {
		vec3 refractionVector = refract( - v, normalize( n ), 1.0 / ior );
		vec3 modelScale;
		modelScale.x = length( vec3( modelMatrix[ 0 ].xyz ) );
		modelScale.y = length( vec3( modelMatrix[ 1 ].xyz ) );
		modelScale.z = length( vec3( modelMatrix[ 2 ].xyz ) );
		return normalize( refractionVector ) * thickness * modelScale;
	}
	float applyIorToRoughness( const in float roughness, const in float ior ) {
		return roughness * clamp( ior * 2.0 - 2.0, 0.0, 1.0 );
	}
	vec4 getTransmissionSample( const in vec2 fragCoord, const in float roughness, const in float ior ) {
		float lod = log2( transmissionSamplerSize.x ) * applyIorToRoughness( roughness, ior );
		return textureBicubic( transmissionSamplerMap, fragCoord.xy, lod );
	}
	vec3 volumeAttenuation( const in float transmissionDistance, const in vec3 attenuationColor, const in float attenuationDistance ) {
		if ( isinf( attenuationDistance ) ) {
			return vec3( 1.0 );
		} else {
			vec3 attenuationCoefficient = -log( attenuationColor ) / attenuationDistance;
			vec3 transmittance = exp( - attenuationCoefficient * transmissionDistance );			return transmittance;
		}
	}
	vec4 getIBLVolumeRefraction( const in vec3 n, const in vec3 v, const in float roughness, const in vec3 diffuseColor,
		const in vec3 specularColor, const in float specularF90, const in vec3 position, const in mat4 modelMatrix,
		const in mat4 viewMatrix, const in mat4 projMatrix, const in float ior, const in float thickness,
		const in vec3 attenuationColor, const in float attenuationDistance ) {
		vec3 transmissionRay = getVolumeTransmissionRay( n, v, thickness, ior, modelMatrix );
		vec3 refractedRayExit = position + transmissionRay;
		vec4 ndcPos = projMatrix * viewMatrix * vec4( refractedRayExit, 1.0 );
		vec2 refractionCoords = ndcPos.xy / ndcPos.w;
		refractionCoords += 1.0;
		refractionCoords /= 2.0;
		vec4 transmittedLight = getTransmissionSample( refractionCoords, roughness, ior );
		vec3 transmittance = diffuseColor * volumeAttenuation( length( transmissionRay ), attenuationColor, attenuationDistance );
		vec3 attenuatedColor = transmittance * transmittedLight.rgb;
		vec3 F = EnvironmentBRDF( n, v, specularColor, specularF90, roughness );
		float transmittanceFactor = ( transmittance.r + transmittance.g + transmittance.b ) / 3.0;
		return vec4( ( 1.0 - F ) * attenuatedColor, 1.0 - ( 1.0 - transmittedLight.a ) * transmittanceFactor );
	}
#endif`,qf=`#if defined( USE_UV ) || defined( USE_ANISOTROPY )
	varying vec2 vUv;
#endif
#ifdef USE_MAP
	varying vec2 vMapUv;
#endif
#ifdef USE_ALPHAMAP
	varying vec2 vAlphaMapUv;
#endif
#ifdef USE_LIGHTMAP
	varying vec2 vLightMapUv;
#endif
#ifdef USE_AOMAP
	varying vec2 vAoMapUv;
#endif
#ifdef USE_BUMPMAP
	varying vec2 vBumpMapUv;
#endif
#ifdef USE_NORMALMAP
	varying vec2 vNormalMapUv;
#endif
#ifdef USE_EMISSIVEMAP
	varying vec2 vEmissiveMapUv;
#endif
#ifdef USE_METALNESSMAP
	varying vec2 vMetalnessMapUv;
#endif
#ifdef USE_ROUGHNESSMAP
	varying vec2 vRoughnessMapUv;
#endif
#ifdef USE_ANISOTROPYMAP
	varying vec2 vAnisotropyMapUv;
#endif
#ifdef USE_CLEARCOATMAP
	varying vec2 vClearcoatMapUv;
#endif
#ifdef USE_CLEARCOAT_NORMALMAP
	varying vec2 vClearcoatNormalMapUv;
#endif
#ifdef USE_CLEARCOAT_ROUGHNESSMAP
	varying vec2 vClearcoatRoughnessMapUv;
#endif
#ifdef USE_IRIDESCENCEMAP
	varying vec2 vIridescenceMapUv;
#endif
#ifdef USE_IRIDESCENCE_THICKNESSMAP
	varying vec2 vIridescenceThicknessMapUv;
#endif
#ifdef USE_SHEEN_COLORMAP
	varying vec2 vSheenColorMapUv;
#endif
#ifdef USE_SHEEN_ROUGHNESSMAP
	varying vec2 vSheenRoughnessMapUv;
#endif
#ifdef USE_SPECULARMAP
	varying vec2 vSpecularMapUv;
#endif
#ifdef USE_SPECULAR_COLORMAP
	varying vec2 vSpecularColorMapUv;
#endif
#ifdef USE_SPECULAR_INTENSITYMAP
	varying vec2 vSpecularIntensityMapUv;
#endif
#ifdef USE_TRANSMISSIONMAP
	uniform mat3 transmissionMapTransform;
	varying vec2 vTransmissionMapUv;
#endif
#ifdef USE_THICKNESSMAP
	uniform mat3 thicknessMapTransform;
	varying vec2 vThicknessMapUv;
#endif`,Xf=`#if defined( USE_UV ) || defined( USE_ANISOTROPY )
	varying vec2 vUv;
#endif
#ifdef USE_MAP
	uniform mat3 mapTransform;
	varying vec2 vMapUv;
#endif
#ifdef USE_ALPHAMAP
	uniform mat3 alphaMapTransform;
	varying vec2 vAlphaMapUv;
#endif
#ifdef USE_LIGHTMAP
	uniform mat3 lightMapTransform;
	varying vec2 vLightMapUv;
#endif
#ifdef USE_AOMAP
	uniform mat3 aoMapTransform;
	varying vec2 vAoMapUv;
#endif
#ifdef USE_BUMPMAP
	uniform mat3 bumpMapTransform;
	varying vec2 vBumpMapUv;
#endif
#ifdef USE_NORMALMAP
	uniform mat3 normalMapTransform;
	varying vec2 vNormalMapUv;
#endif
#ifdef USE_DISPLACEMENTMAP
	uniform mat3 displacementMapTransform;
	varying vec2 vDisplacementMapUv;
#endif
#ifdef USE_EMISSIVEMAP
	uniform mat3 emissiveMapTransform;
	varying vec2 vEmissiveMapUv;
#endif
#ifdef USE_METALNESSMAP
	uniform mat3 metalnessMapTransform;
	varying vec2 vMetalnessMapUv;
#endif
#ifdef USE_ROUGHNESSMAP
	uniform mat3 roughnessMapTransform;
	varying vec2 vRoughnessMapUv;
#endif
#ifdef USE_ANISOTROPYMAP
	uniform mat3 anisotropyMapTransform;
	varying vec2 vAnisotropyMapUv;
#endif
#ifdef USE_CLEARCOATMAP
	uniform mat3 clearcoatMapTransform;
	varying vec2 vClearcoatMapUv;
#endif
#ifdef USE_CLEARCOAT_NORMALMAP
	uniform mat3 clearcoatNormalMapTransform;
	varying vec2 vClearcoatNormalMapUv;
#endif
#ifdef USE_CLEARCOAT_ROUGHNESSMAP
	uniform mat3 clearcoatRoughnessMapTransform;
	varying vec2 vClearcoatRoughnessMapUv;
#endif
#ifdef USE_SHEEN_COLORMAP
	uniform mat3 sheenColorMapTransform;
	varying vec2 vSheenColorMapUv;
#endif
#ifdef USE_SHEEN_ROUGHNESSMAP
	uniform mat3 sheenRoughnessMapTransform;
	varying vec2 vSheenRoughnessMapUv;
#endif
#ifdef USE_IRIDESCENCEMAP
	uniform mat3 iridescenceMapTransform;
	varying vec2 vIridescenceMapUv;
#endif
#ifdef USE_IRIDESCENCE_THICKNESSMAP
	uniform mat3 iridescenceThicknessMapTransform;
	varying vec2 vIridescenceThicknessMapUv;
#endif
#ifdef USE_SPECULARMAP
	uniform mat3 specularMapTransform;
	varying vec2 vSpecularMapUv;
#endif
#ifdef USE_SPECULAR_COLORMAP
	uniform mat3 specularColorMapTransform;
	varying vec2 vSpecularColorMapUv;
#endif
#ifdef USE_SPECULAR_INTENSITYMAP
	uniform mat3 specularIntensityMapTransform;
	varying vec2 vSpecularIntensityMapUv;
#endif
#ifdef USE_TRANSMISSIONMAP
	uniform mat3 transmissionMapTransform;
	varying vec2 vTransmissionMapUv;
#endif
#ifdef USE_THICKNESSMAP
	uniform mat3 thicknessMapTransform;
	varying vec2 vThicknessMapUv;
#endif`,Yf=`#if defined( USE_UV ) || defined( USE_ANISOTROPY )
	vUv = vec3( uv, 1 ).xy;
#endif
#ifdef USE_MAP
	vMapUv = ( mapTransform * vec3( MAP_UV, 1 ) ).xy;
#endif
#ifdef USE_ALPHAMAP
	vAlphaMapUv = ( alphaMapTransform * vec3( ALPHAMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_LIGHTMAP
	vLightMapUv = ( lightMapTransform * vec3( LIGHTMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_AOMAP
	vAoMapUv = ( aoMapTransform * vec3( AOMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_BUMPMAP
	vBumpMapUv = ( bumpMapTransform * vec3( BUMPMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_NORMALMAP
	vNormalMapUv = ( normalMapTransform * vec3( NORMALMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_DISPLACEMENTMAP
	vDisplacementMapUv = ( displacementMapTransform * vec3( DISPLACEMENTMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_EMISSIVEMAP
	vEmissiveMapUv = ( emissiveMapTransform * vec3( EMISSIVEMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_METALNESSMAP
	vMetalnessMapUv = ( metalnessMapTransform * vec3( METALNESSMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_ROUGHNESSMAP
	vRoughnessMapUv = ( roughnessMapTransform * vec3( ROUGHNESSMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_ANISOTROPYMAP
	vAnisotropyMapUv = ( anisotropyMapTransform * vec3( ANISOTROPYMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_CLEARCOATMAP
	vClearcoatMapUv = ( clearcoatMapTransform * vec3( CLEARCOATMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_CLEARCOAT_NORMALMAP
	vClearcoatNormalMapUv = ( clearcoatNormalMapTransform * vec3( CLEARCOAT_NORMALMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_CLEARCOAT_ROUGHNESSMAP
	vClearcoatRoughnessMapUv = ( clearcoatRoughnessMapTransform * vec3( CLEARCOAT_ROUGHNESSMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_IRIDESCENCEMAP
	vIridescenceMapUv = ( iridescenceMapTransform * vec3( IRIDESCENCEMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_IRIDESCENCE_THICKNESSMAP
	vIridescenceThicknessMapUv = ( iridescenceThicknessMapTransform * vec3( IRIDESCENCE_THICKNESSMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_SHEEN_COLORMAP
	vSheenColorMapUv = ( sheenColorMapTransform * vec3( SHEEN_COLORMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_SHEEN_ROUGHNESSMAP
	vSheenRoughnessMapUv = ( sheenRoughnessMapTransform * vec3( SHEEN_ROUGHNESSMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_SPECULARMAP
	vSpecularMapUv = ( specularMapTransform * vec3( SPECULARMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_SPECULAR_COLORMAP
	vSpecularColorMapUv = ( specularColorMapTransform * vec3( SPECULAR_COLORMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_SPECULAR_INTENSITYMAP
	vSpecularIntensityMapUv = ( specularIntensityMapTransform * vec3( SPECULAR_INTENSITYMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_TRANSMISSIONMAP
	vTransmissionMapUv = ( transmissionMapTransform * vec3( TRANSMISSIONMAP_UV, 1 ) ).xy;
#endif
#ifdef USE_THICKNESSMAP
	vThicknessMapUv = ( thicknessMapTransform * vec3( THICKNESSMAP_UV, 1 ) ).xy;
#endif`,$f=`#if defined( USE_ENVMAP ) || defined( DISTANCE ) || defined ( USE_SHADOWMAP ) || defined ( USE_TRANSMISSION ) || NUM_SPOT_LIGHT_COORDS > 0
	vec4 worldPosition = vec4( transformed, 1.0 );
	#ifdef USE_BATCHING
		worldPosition = batchingMatrix * worldPosition;
	#endif
	#ifdef USE_INSTANCING
		worldPosition = instanceMatrix * worldPosition;
	#endif
	worldPosition = modelMatrix * worldPosition;
#endif`,jf=`varying vec2 vUv;
uniform mat3 uvTransform;
void main() {
	vUv = ( uvTransform * vec3( uv, 1 ) ).xy;
	gl_Position = vec4( position.xy, 1.0, 1.0 );
}`,Kf=`uniform sampler2D t2D;
uniform float backgroundIntensity;
varying vec2 vUv;
void main() {
	vec4 texColor = texture2D( t2D, vUv );
	#ifdef DECODE_VIDEO_TEXTURE
		texColor = vec4( mix( pow( texColor.rgb * 0.9478672986 + vec3( 0.0521327014 ), vec3( 2.4 ) ), texColor.rgb * 0.0773993808, vec3( lessThanEqual( texColor.rgb, vec3( 0.04045 ) ) ) ), texColor.w );
	#endif
	texColor.rgb *= backgroundIntensity;
	gl_FragColor = texColor;
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
}`,Jf=`varying vec3 vWorldDirection;
#include <common>
void main() {
	vWorldDirection = transformDirection( position, modelMatrix );
	#include <begin_vertex>
	#include <project_vertex>
	gl_Position.z = gl_Position.w;
}`,Zf=`#ifdef ENVMAP_TYPE_CUBE
	uniform samplerCube envMap;
#elif defined( ENVMAP_TYPE_CUBE_UV )
	uniform sampler2D envMap;
#endif
uniform float flipEnvMap;
uniform float backgroundBlurriness;
uniform float backgroundIntensity;
varying vec3 vWorldDirection;
#include <cube_uv_reflection_fragment>
void main() {
	#ifdef ENVMAP_TYPE_CUBE
		vec4 texColor = textureCube( envMap, vec3( flipEnvMap * vWorldDirection.x, vWorldDirection.yz ) );
	#elif defined( ENVMAP_TYPE_CUBE_UV )
		vec4 texColor = textureCubeUV( envMap, vWorldDirection, backgroundBlurriness );
	#else
		vec4 texColor = vec4( 0.0, 0.0, 0.0, 1.0 );
	#endif
	texColor.rgb *= backgroundIntensity;
	gl_FragColor = texColor;
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
}`,Qf=`varying vec3 vWorldDirection;
#include <common>
void main() {
	vWorldDirection = transformDirection( position, modelMatrix );
	#include <begin_vertex>
	#include <project_vertex>
	gl_Position.z = gl_Position.w;
}`,em=`uniform samplerCube tCube;
uniform float tFlip;
uniform float opacity;
varying vec3 vWorldDirection;
void main() {
	vec4 texColor = textureCube( tCube, vec3( tFlip * vWorldDirection.x, vWorldDirection.yz ) );
	gl_FragColor = texColor;
	gl_FragColor.a *= opacity;
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
}`,tm=`#include <common>
#include <batching_pars_vertex>
#include <uv_pars_vertex>
#include <displacementmap_pars_vertex>
#include <morphtarget_pars_vertex>
#include <skinning_pars_vertex>
#include <logdepthbuf_pars_vertex>
#include <clipping_planes_pars_vertex>
varying vec2 vHighPrecisionZW;
void main() {
	#include <uv_vertex>
	#include <batching_vertex>
	#include <skinbase_vertex>
	#ifdef USE_DISPLACEMENTMAP
		#include <beginnormal_vertex>
		#include <morphnormal_vertex>
		#include <skinnormal_vertex>
	#endif
	#include <begin_vertex>
	#include <morphtarget_vertex>
	#include <skinning_vertex>
	#include <displacementmap_vertex>
	#include <project_vertex>
	#include <logdepthbuf_vertex>
	#include <clipping_planes_vertex>
	vHighPrecisionZW = gl_Position.zw;
}`,nm=`#if DEPTH_PACKING == 3200
	uniform float opacity;
#endif
#include <common>
#include <packing>
#include <uv_pars_fragment>
#include <map_pars_fragment>
#include <alphamap_pars_fragment>
#include <alphatest_pars_fragment>
#include <alphahash_pars_fragment>
#include <logdepthbuf_pars_fragment>
#include <clipping_planes_pars_fragment>
varying vec2 vHighPrecisionZW;
void main() {
	#include <clipping_planes_fragment>
	vec4 diffuseColor = vec4( 1.0 );
	#if DEPTH_PACKING == 3200
		diffuseColor.a = opacity;
	#endif
	#include <map_fragment>
	#include <alphamap_fragment>
	#include <alphatest_fragment>
	#include <alphahash_fragment>
	#include <logdepthbuf_fragment>
	float fragCoordZ = 0.5 * vHighPrecisionZW[0] / vHighPrecisionZW[1] + 0.5;
	#if DEPTH_PACKING == 3200
		gl_FragColor = vec4( vec3( 1.0 - fragCoordZ ), opacity );
	#elif DEPTH_PACKING == 3201
		gl_FragColor = packDepthToRGBA( fragCoordZ );
	#endif
}`,im=`#define DISTANCE
varying vec3 vWorldPosition;
#include <common>
#include <batching_pars_vertex>
#include <uv_pars_vertex>
#include <displacementmap_pars_vertex>
#include <morphtarget_pars_vertex>
#include <skinning_pars_vertex>
#include <clipping_planes_pars_vertex>
void main() {
	#include <uv_vertex>
	#include <batching_vertex>
	#include <skinbase_vertex>
	#ifdef USE_DISPLACEMENTMAP
		#include <beginnormal_vertex>
		#include <morphnormal_vertex>
		#include <skinnormal_vertex>
	#endif
	#include <begin_vertex>
	#include <morphtarget_vertex>
	#include <skinning_vertex>
	#include <displacementmap_vertex>
	#include <project_vertex>
	#include <worldpos_vertex>
	#include <clipping_planes_vertex>
	vWorldPosition = worldPosition.xyz;
}`,sm=`#define DISTANCE
uniform vec3 referencePosition;
uniform float nearDistance;
uniform float farDistance;
varying vec3 vWorldPosition;
#include <common>
#include <packing>
#include <uv_pars_fragment>
#include <map_pars_fragment>
#include <alphamap_pars_fragment>
#include <alphatest_pars_fragment>
#include <alphahash_pars_fragment>
#include <clipping_planes_pars_fragment>
void main () {
	#include <clipping_planes_fragment>
	vec4 diffuseColor = vec4( 1.0 );
	#include <map_fragment>
	#include <alphamap_fragment>
	#include <alphatest_fragment>
	#include <alphahash_fragment>
	float dist = length( vWorldPosition - referencePosition );
	dist = ( dist - nearDistance ) / ( farDistance - nearDistance );
	dist = saturate( dist );
	gl_FragColor = packDepthToRGBA( dist );
}`,rm=`varying vec3 vWorldDirection;
#include <common>
void main() {
	vWorldDirection = transformDirection( position, modelMatrix );
	#include <begin_vertex>
	#include <project_vertex>
}`,am=`uniform sampler2D tEquirect;
varying vec3 vWorldDirection;
#include <common>
void main() {
	vec3 direction = normalize( vWorldDirection );
	vec2 sampleUV = equirectUv( direction );
	gl_FragColor = texture2D( tEquirect, sampleUV );
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
}`,om=`uniform float scale;
attribute float lineDistance;
varying float vLineDistance;
#include <common>
#include <uv_pars_vertex>
#include <color_pars_vertex>
#include <fog_pars_vertex>
#include <morphtarget_pars_vertex>
#include <logdepthbuf_pars_vertex>
#include <clipping_planes_pars_vertex>
void main() {
	vLineDistance = scale * lineDistance;
	#include <uv_vertex>
	#include <color_vertex>
	#include <morphcolor_vertex>
	#include <begin_vertex>
	#include <morphtarget_vertex>
	#include <project_vertex>
	#include <logdepthbuf_vertex>
	#include <clipping_planes_vertex>
	#include <fog_vertex>
}`,lm=`uniform vec3 diffuse;
uniform float opacity;
uniform float dashSize;
uniform float totalSize;
varying float vLineDistance;
#include <common>
#include <color_pars_fragment>
#include <uv_pars_fragment>
#include <map_pars_fragment>
#include <fog_pars_fragment>
#include <logdepthbuf_pars_fragment>
#include <clipping_planes_pars_fragment>
void main() {
	#include <clipping_planes_fragment>
	if ( mod( vLineDistance, totalSize ) > dashSize ) {
		discard;
	}
	vec3 outgoingLight = vec3( 0.0 );
	vec4 diffuseColor = vec4( diffuse, opacity );
	#include <logdepthbuf_fragment>
	#include <map_fragment>
	#include <color_fragment>
	outgoingLight = diffuseColor.rgb;
	#include <opaque_fragment>
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
	#include <fog_fragment>
	#include <premultiplied_alpha_fragment>
}`,dm=`#include <common>
#include <batching_pars_vertex>
#include <uv_pars_vertex>
#include <envmap_pars_vertex>
#include <color_pars_vertex>
#include <fog_pars_vertex>
#include <morphtarget_pars_vertex>
#include <skinning_pars_vertex>
#include <logdepthbuf_pars_vertex>
#include <clipping_planes_pars_vertex>
void main() {
	#include <uv_vertex>
	#include <color_vertex>
	#include <morphcolor_vertex>
	#include <batching_vertex>
	#if defined ( USE_ENVMAP ) || defined ( USE_SKINNING )
		#include <beginnormal_vertex>
		#include <morphnormal_vertex>
		#include <skinbase_vertex>
		#include <skinnormal_vertex>
		#include <defaultnormal_vertex>
	#endif
	#include <begin_vertex>
	#include <morphtarget_vertex>
	#include <skinning_vertex>
	#include <project_vertex>
	#include <logdepthbuf_vertex>
	#include <clipping_planes_vertex>
	#include <worldpos_vertex>
	#include <envmap_vertex>
	#include <fog_vertex>
}`,cm=`uniform vec3 diffuse;
uniform float opacity;
#ifndef FLAT_SHADED
	varying vec3 vNormal;
#endif
#include <common>
#include <dithering_pars_fragment>
#include <color_pars_fragment>
#include <uv_pars_fragment>
#include <map_pars_fragment>
#include <alphamap_pars_fragment>
#include <alphatest_pars_fragment>
#include <alphahash_pars_fragment>
#include <aomap_pars_fragment>
#include <lightmap_pars_fragment>
#include <envmap_common_pars_fragment>
#include <envmap_pars_fragment>
#include <fog_pars_fragment>
#include <specularmap_pars_fragment>
#include <logdepthbuf_pars_fragment>
#include <clipping_planes_pars_fragment>
void main() {
	#include <clipping_planes_fragment>
	vec4 diffuseColor = vec4( diffuse, opacity );
	#include <logdepthbuf_fragment>
	#include <map_fragment>
	#include <color_fragment>
	#include <alphamap_fragment>
	#include <alphatest_fragment>
	#include <alphahash_fragment>
	#include <specularmap_fragment>
	ReflectedLight reflectedLight = ReflectedLight( vec3( 0.0 ), vec3( 0.0 ), vec3( 0.0 ), vec3( 0.0 ) );
	#ifdef USE_LIGHTMAP
		vec4 lightMapTexel = texture2D( lightMap, vLightMapUv );
		reflectedLight.indirectDiffuse += lightMapTexel.rgb * lightMapIntensity * RECIPROCAL_PI;
	#else
		reflectedLight.indirectDiffuse += vec3( 1.0 );
	#endif
	#include <aomap_fragment>
	reflectedLight.indirectDiffuse *= diffuseColor.rgb;
	vec3 outgoingLight = reflectedLight.indirectDiffuse;
	#include <envmap_fragment>
	#include <opaque_fragment>
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
	#include <fog_fragment>
	#include <premultiplied_alpha_fragment>
	#include <dithering_fragment>
}`,um=`#define LAMBERT
varying vec3 vViewPosition;
#include <common>
#include <batching_pars_vertex>
#include <uv_pars_vertex>
#include <displacementmap_pars_vertex>
#include <envmap_pars_vertex>
#include <color_pars_vertex>
#include <fog_pars_vertex>
#include <normal_pars_vertex>
#include <morphtarget_pars_vertex>
#include <skinning_pars_vertex>
#include <shadowmap_pars_vertex>
#include <logdepthbuf_pars_vertex>
#include <clipping_planes_pars_vertex>
void main() {
	#include <uv_vertex>
	#include <color_vertex>
	#include <morphcolor_vertex>
	#include <batching_vertex>
	#include <beginnormal_vertex>
	#include <morphnormal_vertex>
	#include <skinbase_vertex>
	#include <skinnormal_vertex>
	#include <defaultnormal_vertex>
	#include <normal_vertex>
	#include <begin_vertex>
	#include <morphtarget_vertex>
	#include <skinning_vertex>
	#include <displacementmap_vertex>
	#include <project_vertex>
	#include <logdepthbuf_vertex>
	#include <clipping_planes_vertex>
	vViewPosition = - mvPosition.xyz;
	#include <worldpos_vertex>
	#include <envmap_vertex>
	#include <shadowmap_vertex>
	#include <fog_vertex>
}`,hm=`#define LAMBERT
uniform vec3 diffuse;
uniform vec3 emissive;
uniform float opacity;
#include <common>
#include <packing>
#include <dithering_pars_fragment>
#include <color_pars_fragment>
#include <uv_pars_fragment>
#include <map_pars_fragment>
#include <alphamap_pars_fragment>
#include <alphatest_pars_fragment>
#include <alphahash_pars_fragment>
#include <aomap_pars_fragment>
#include <lightmap_pars_fragment>
#include <emissivemap_pars_fragment>
#include <envmap_common_pars_fragment>
#include <envmap_pars_fragment>
#include <fog_pars_fragment>
#include <bsdfs>
#include <lights_pars_begin>
#include <normal_pars_fragment>
#include <lights_lambert_pars_fragment>
#include <shadowmap_pars_fragment>
#include <bumpmap_pars_fragment>
#include <normalmap_pars_fragment>
#include <specularmap_pars_fragment>
#include <logdepthbuf_pars_fragment>
#include <clipping_planes_pars_fragment>
void main() {
	#include <clipping_planes_fragment>
	vec4 diffuseColor = vec4( diffuse, opacity );
	ReflectedLight reflectedLight = ReflectedLight( vec3( 0.0 ), vec3( 0.0 ), vec3( 0.0 ), vec3( 0.0 ) );
	vec3 totalEmissiveRadiance = emissive;
	#include <logdepthbuf_fragment>
	#include <map_fragment>
	#include <color_fragment>
	#include <alphamap_fragment>
	#include <alphatest_fragment>
	#include <alphahash_fragment>
	#include <specularmap_fragment>
	#include <normal_fragment_begin>
	#include <normal_fragment_maps>
	#include <emissivemap_fragment>
	#include <lights_lambert_fragment>
	#include <lights_fragment_begin>
	#include <lights_fragment_maps>
	#include <lights_fragment_end>
	#include <aomap_fragment>
	vec3 outgoingLight = reflectedLight.directDiffuse + reflectedLight.indirectDiffuse + totalEmissiveRadiance;
	#include <envmap_fragment>
	#include <opaque_fragment>
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
	#include <fog_fragment>
	#include <premultiplied_alpha_fragment>
	#include <dithering_fragment>
}`,pm=`#define MATCAP
varying vec3 vViewPosition;
#include <common>
#include <batching_pars_vertex>
#include <uv_pars_vertex>
#include <color_pars_vertex>
#include <displacementmap_pars_vertex>
#include <fog_pars_vertex>
#include <normal_pars_vertex>
#include <morphtarget_pars_vertex>
#include <skinning_pars_vertex>
#include <logdepthbuf_pars_vertex>
#include <clipping_planes_pars_vertex>
void main() {
	#include <uv_vertex>
	#include <color_vertex>
	#include <morphcolor_vertex>
	#include <batching_vertex>
	#include <beginnormal_vertex>
	#include <morphnormal_vertex>
	#include <skinbase_vertex>
	#include <skinnormal_vertex>
	#include <defaultnormal_vertex>
	#include <normal_vertex>
	#include <begin_vertex>
	#include <morphtarget_vertex>
	#include <skinning_vertex>
	#include <displacementmap_vertex>
	#include <project_vertex>
	#include <logdepthbuf_vertex>
	#include <clipping_planes_vertex>
	#include <fog_vertex>
	vViewPosition = - mvPosition.xyz;
}`,fm=`#define MATCAP
uniform vec3 diffuse;
uniform float opacity;
uniform sampler2D matcap;
varying vec3 vViewPosition;
#include <common>
#include <dithering_pars_fragment>
#include <color_pars_fragment>
#include <uv_pars_fragment>
#include <map_pars_fragment>
#include <alphamap_pars_fragment>
#include <alphatest_pars_fragment>
#include <alphahash_pars_fragment>
#include <fog_pars_fragment>
#include <normal_pars_fragment>
#include <bumpmap_pars_fragment>
#include <normalmap_pars_fragment>
#include <logdepthbuf_pars_fragment>
#include <clipping_planes_pars_fragment>
void main() {
	#include <clipping_planes_fragment>
	vec4 diffuseColor = vec4( diffuse, opacity );
	#include <logdepthbuf_fragment>
	#include <map_fragment>
	#include <color_fragment>
	#include <alphamap_fragment>
	#include <alphatest_fragment>
	#include <alphahash_fragment>
	#include <normal_fragment_begin>
	#include <normal_fragment_maps>
	vec3 viewDir = normalize( vViewPosition );
	vec3 x = normalize( vec3( viewDir.z, 0.0, - viewDir.x ) );
	vec3 y = cross( viewDir, x );
	vec2 uv = vec2( dot( x, normal ), dot( y, normal ) ) * 0.495 + 0.5;
	#ifdef USE_MATCAP
		vec4 matcapColor = texture2D( matcap, uv );
	#else
		vec4 matcapColor = vec4( vec3( mix( 0.2, 0.8, uv.y ) ), 1.0 );
	#endif
	vec3 outgoingLight = diffuseColor.rgb * matcapColor.rgb;
	#include <opaque_fragment>
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
	#include <fog_fragment>
	#include <premultiplied_alpha_fragment>
	#include <dithering_fragment>
}`,mm=`#define NORMAL
#if defined( FLAT_SHADED ) || defined( USE_BUMPMAP ) || defined( USE_NORMALMAP_TANGENTSPACE )
	varying vec3 vViewPosition;
#endif
#include <common>
#include <batching_pars_vertex>
#include <uv_pars_vertex>
#include <displacementmap_pars_vertex>
#include <normal_pars_vertex>
#include <morphtarget_pars_vertex>
#include <skinning_pars_vertex>
#include <logdepthbuf_pars_vertex>
#include <clipping_planes_pars_vertex>
void main() {
	#include <uv_vertex>
	#include <batching_vertex>
	#include <beginnormal_vertex>
	#include <morphnormal_vertex>
	#include <skinbase_vertex>
	#include <skinnormal_vertex>
	#include <defaultnormal_vertex>
	#include <normal_vertex>
	#include <begin_vertex>
	#include <morphtarget_vertex>
	#include <skinning_vertex>
	#include <displacementmap_vertex>
	#include <project_vertex>
	#include <logdepthbuf_vertex>
	#include <clipping_planes_vertex>
#if defined( FLAT_SHADED ) || defined( USE_BUMPMAP ) || defined( USE_NORMALMAP_TANGENTSPACE )
	vViewPosition = - mvPosition.xyz;
#endif
}`,xm=`#define NORMAL
uniform float opacity;
#if defined( FLAT_SHADED ) || defined( USE_BUMPMAP ) || defined( USE_NORMALMAP_TANGENTSPACE )
	varying vec3 vViewPosition;
#endif
#include <packing>
#include <uv_pars_fragment>
#include <normal_pars_fragment>
#include <bumpmap_pars_fragment>
#include <normalmap_pars_fragment>
#include <logdepthbuf_pars_fragment>
#include <clipping_planes_pars_fragment>
void main() {
	#include <clipping_planes_fragment>
	#include <logdepthbuf_fragment>
	#include <normal_fragment_begin>
	#include <normal_fragment_maps>
	gl_FragColor = vec4( packNormalToRGB( normal ), opacity );
	#ifdef OPAQUE
		gl_FragColor.a = 1.0;
	#endif
}`,gm=`#define PHONG
varying vec3 vViewPosition;
#include <common>
#include <batching_pars_vertex>
#include <uv_pars_vertex>
#include <displacementmap_pars_vertex>
#include <envmap_pars_vertex>
#include <color_pars_vertex>
#include <fog_pars_vertex>
#include <normal_pars_vertex>
#include <morphtarget_pars_vertex>
#include <skinning_pars_vertex>
#include <shadowmap_pars_vertex>
#include <logdepthbuf_pars_vertex>
#include <clipping_planes_pars_vertex>
void main() {
	#include <uv_vertex>
	#include <color_vertex>
	#include <morphcolor_vertex>
	#include <batching_vertex>
	#include <beginnormal_vertex>
	#include <morphnormal_vertex>
	#include <skinbase_vertex>
	#include <skinnormal_vertex>
	#include <defaultnormal_vertex>
	#include <normal_vertex>
	#include <begin_vertex>
	#include <morphtarget_vertex>
	#include <skinning_vertex>
	#include <displacementmap_vertex>
	#include <project_vertex>
	#include <logdepthbuf_vertex>
	#include <clipping_planes_vertex>
	vViewPosition = - mvPosition.xyz;
	#include <worldpos_vertex>
	#include <envmap_vertex>
	#include <shadowmap_vertex>
	#include <fog_vertex>
}`,ym=`#define PHONG
uniform vec3 diffuse;
uniform vec3 emissive;
uniform vec3 specular;
uniform float shininess;
uniform float opacity;
#include <common>
#include <packing>
#include <dithering_pars_fragment>
#include <color_pars_fragment>
#include <uv_pars_fragment>
#include <map_pars_fragment>
#include <alphamap_pars_fragment>
#include <alphatest_pars_fragment>
#include <alphahash_pars_fragment>
#include <aomap_pars_fragment>
#include <lightmap_pars_fragment>
#include <emissivemap_pars_fragment>
#include <envmap_common_pars_fragment>
#include <envmap_pars_fragment>
#include <fog_pars_fragment>
#include <bsdfs>
#include <lights_pars_begin>
#include <normal_pars_fragment>
#include <lights_phong_pars_fragment>
#include <shadowmap_pars_fragment>
#include <bumpmap_pars_fragment>
#include <normalmap_pars_fragment>
#include <specularmap_pars_fragment>
#include <logdepthbuf_pars_fragment>
#include <clipping_planes_pars_fragment>
void main() {
	#include <clipping_planes_fragment>
	vec4 diffuseColor = vec4( diffuse, opacity );
	ReflectedLight reflectedLight = ReflectedLight( vec3( 0.0 ), vec3( 0.0 ), vec3( 0.0 ), vec3( 0.0 ) );
	vec3 totalEmissiveRadiance = emissive;
	#include <logdepthbuf_fragment>
	#include <map_fragment>
	#include <color_fragment>
	#include <alphamap_fragment>
	#include <alphatest_fragment>
	#include <alphahash_fragment>
	#include <specularmap_fragment>
	#include <normal_fragment_begin>
	#include <normal_fragment_maps>
	#include <emissivemap_fragment>
	#include <lights_phong_fragment>
	#include <lights_fragment_begin>
	#include <lights_fragment_maps>
	#include <lights_fragment_end>
	#include <aomap_fragment>
	vec3 outgoingLight = reflectedLight.directDiffuse + reflectedLight.indirectDiffuse + reflectedLight.directSpecular + reflectedLight.indirectSpecular + totalEmissiveRadiance;
	#include <envmap_fragment>
	#include <opaque_fragment>
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
	#include <fog_fragment>
	#include <premultiplied_alpha_fragment>
	#include <dithering_fragment>
}`,Sm=`#define STANDARD
varying vec3 vViewPosition;
#ifdef USE_TRANSMISSION
	varying vec3 vWorldPosition;
#endif
#include <common>
#include <batching_pars_vertex>
#include <uv_pars_vertex>
#include <displacementmap_pars_vertex>
#include <color_pars_vertex>
#include <fog_pars_vertex>
#include <normal_pars_vertex>
#include <morphtarget_pars_vertex>
#include <skinning_pars_vertex>
#include <shadowmap_pars_vertex>
#include <logdepthbuf_pars_vertex>
#include <clipping_planes_pars_vertex>
void main() {
	#include <uv_vertex>
	#include <color_vertex>
	#include <morphcolor_vertex>
	#include <batching_vertex>
	#include <beginnormal_vertex>
	#include <morphnormal_vertex>
	#include <skinbase_vertex>
	#include <skinnormal_vertex>
	#include <defaultnormal_vertex>
	#include <normal_vertex>
	#include <begin_vertex>
	#include <morphtarget_vertex>
	#include <skinning_vertex>
	#include <displacementmap_vertex>
	#include <project_vertex>
	#include <logdepthbuf_vertex>
	#include <clipping_planes_vertex>
	vViewPosition = - mvPosition.xyz;
	#include <worldpos_vertex>
	#include <shadowmap_vertex>
	#include <fog_vertex>
#ifdef USE_TRANSMISSION
	vWorldPosition = worldPosition.xyz;
#endif
}`,bm=`#define STANDARD
#ifdef PHYSICAL
	#define IOR
	#define USE_SPECULAR
#endif
uniform vec3 diffuse;
uniform vec3 emissive;
uniform float roughness;
uniform float metalness;
uniform float opacity;
#ifdef IOR
	uniform float ior;
#endif
#ifdef USE_SPECULAR
	uniform float specularIntensity;
	uniform vec3 specularColor;
	#ifdef USE_SPECULAR_COLORMAP
		uniform sampler2D specularColorMap;
	#endif
	#ifdef USE_SPECULAR_INTENSITYMAP
		uniform sampler2D specularIntensityMap;
	#endif
#endif
#ifdef USE_CLEARCOAT
	uniform float clearcoat;
	uniform float clearcoatRoughness;
#endif
#ifdef USE_IRIDESCENCE
	uniform float iridescence;
	uniform float iridescenceIOR;
	uniform float iridescenceThicknessMinimum;
	uniform float iridescenceThicknessMaximum;
#endif
#ifdef USE_SHEEN
	uniform vec3 sheenColor;
	uniform float sheenRoughness;
	#ifdef USE_SHEEN_COLORMAP
		uniform sampler2D sheenColorMap;
	#endif
	#ifdef USE_SHEEN_ROUGHNESSMAP
		uniform sampler2D sheenRoughnessMap;
	#endif
#endif
#ifdef USE_ANISOTROPY
	uniform vec2 anisotropyVector;
	#ifdef USE_ANISOTROPYMAP
		uniform sampler2D anisotropyMap;
	#endif
#endif
varying vec3 vViewPosition;
#include <common>
#include <packing>
#include <dithering_pars_fragment>
#include <color_pars_fragment>
#include <uv_pars_fragment>
#include <map_pars_fragment>
#include <alphamap_pars_fragment>
#include <alphatest_pars_fragment>
#include <alphahash_pars_fragment>
#include <aomap_pars_fragment>
#include <lightmap_pars_fragment>
#include <emissivemap_pars_fragment>
#include <iridescence_fragment>
#include <cube_uv_reflection_fragment>
#include <envmap_common_pars_fragment>
#include <envmap_physical_pars_fragment>
#include <fog_pars_fragment>
#include <lights_pars_begin>
#include <normal_pars_fragment>
#include <lights_physical_pars_fragment>
#include <transmission_pars_fragment>
#include <shadowmap_pars_fragment>
#include <bumpmap_pars_fragment>
#include <normalmap_pars_fragment>
#include <clearcoat_pars_fragment>
#include <iridescence_pars_fragment>
#include <roughnessmap_pars_fragment>
#include <metalnessmap_pars_fragment>
#include <logdepthbuf_pars_fragment>
#include <clipping_planes_pars_fragment>
void main() {
	#include <clipping_planes_fragment>
	vec4 diffuseColor = vec4( diffuse, opacity );
	ReflectedLight reflectedLight = ReflectedLight( vec3( 0.0 ), vec3( 0.0 ), vec3( 0.0 ), vec3( 0.0 ) );
	vec3 totalEmissiveRadiance = emissive;
	#include <logdepthbuf_fragment>
	#include <map_fragment>
	#include <color_fragment>
	#include <alphamap_fragment>
	#include <alphatest_fragment>
	#include <alphahash_fragment>
	#include <roughnessmap_fragment>
	#include <metalnessmap_fragment>
	#include <normal_fragment_begin>
	#include <normal_fragment_maps>
	#include <clearcoat_normal_fragment_begin>
	#include <clearcoat_normal_fragment_maps>
	#include <emissivemap_fragment>
	#include <lights_physical_fragment>
	#include <lights_fragment_begin>
	#include <lights_fragment_maps>
	#include <lights_fragment_end>
	#include <aomap_fragment>
	vec3 totalDiffuse = reflectedLight.directDiffuse + reflectedLight.indirectDiffuse;
	vec3 totalSpecular = reflectedLight.directSpecular + reflectedLight.indirectSpecular;
	#include <transmission_fragment>
	vec3 outgoingLight = totalDiffuse + totalSpecular + totalEmissiveRadiance;
	#ifdef USE_SHEEN
		float sheenEnergyComp = 1.0 - 0.157 * max3( material.sheenColor );
		outgoingLight = outgoingLight * sheenEnergyComp + sheenSpecularDirect + sheenSpecularIndirect;
	#endif
	#ifdef USE_CLEARCOAT
		float dotNVcc = saturate( dot( geometryClearcoatNormal, geometryViewDir ) );
		vec3 Fcc = F_Schlick( material.clearcoatF0, material.clearcoatF90, dotNVcc );
		outgoingLight = outgoingLight * ( 1.0 - material.clearcoat * Fcc ) + ( clearcoatSpecularDirect + clearcoatSpecularIndirect ) * material.clearcoat;
	#endif
	#include <opaque_fragment>
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
	#include <fog_fragment>
	#include <premultiplied_alpha_fragment>
	#include <dithering_fragment>
}`,Cm=`#define TOON
varying vec3 vViewPosition;
#include <common>
#include <batching_pars_vertex>
#include <uv_pars_vertex>
#include <displacementmap_pars_vertex>
#include <color_pars_vertex>
#include <fog_pars_vertex>
#include <normal_pars_vertex>
#include <morphtarget_pars_vertex>
#include <skinning_pars_vertex>
#include <shadowmap_pars_vertex>
#include <logdepthbuf_pars_vertex>
#include <clipping_planes_pars_vertex>
void main() {
	#include <uv_vertex>
	#include <color_vertex>
	#include <morphcolor_vertex>
	#include <batching_vertex>
	#include <beginnormal_vertex>
	#include <morphnormal_vertex>
	#include <skinbase_vertex>
	#include <skinnormal_vertex>
	#include <defaultnormal_vertex>
	#include <normal_vertex>
	#include <begin_vertex>
	#include <morphtarget_vertex>
	#include <skinning_vertex>
	#include <displacementmap_vertex>
	#include <project_vertex>
	#include <logdepthbuf_vertex>
	#include <clipping_planes_vertex>
	vViewPosition = - mvPosition.xyz;
	#include <worldpos_vertex>
	#include <shadowmap_vertex>
	#include <fog_vertex>
}`,Em=`#define TOON
uniform vec3 diffuse;
uniform vec3 emissive;
uniform float opacity;
#include <common>
#include <packing>
#include <dithering_pars_fragment>
#include <color_pars_fragment>
#include <uv_pars_fragment>
#include <map_pars_fragment>
#include <alphamap_pars_fragment>
#include <alphatest_pars_fragment>
#include <alphahash_pars_fragment>
#include <aomap_pars_fragment>
#include <lightmap_pars_fragment>
#include <emissivemap_pars_fragment>
#include <gradientmap_pars_fragment>
#include <fog_pars_fragment>
#include <bsdfs>
#include <lights_pars_begin>
#include <normal_pars_fragment>
#include <lights_toon_pars_fragment>
#include <shadowmap_pars_fragment>
#include <bumpmap_pars_fragment>
#include <normalmap_pars_fragment>
#include <logdepthbuf_pars_fragment>
#include <clipping_planes_pars_fragment>
void main() {
	#include <clipping_planes_fragment>
	vec4 diffuseColor = vec4( diffuse, opacity );
	ReflectedLight reflectedLight = ReflectedLight( vec3( 0.0 ), vec3( 0.0 ), vec3( 0.0 ), vec3( 0.0 ) );
	vec3 totalEmissiveRadiance = emissive;
	#include <logdepthbuf_fragment>
	#include <map_fragment>
	#include <color_fragment>
	#include <alphamap_fragment>
	#include <alphatest_fragment>
	#include <alphahash_fragment>
	#include <normal_fragment_begin>
	#include <normal_fragment_maps>
	#include <emissivemap_fragment>
	#include <lights_toon_fragment>
	#include <lights_fragment_begin>
	#include <lights_fragment_maps>
	#include <lights_fragment_end>
	#include <aomap_fragment>
	vec3 outgoingLight = reflectedLight.directDiffuse + reflectedLight.indirectDiffuse + totalEmissiveRadiance;
	#include <opaque_fragment>
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
	#include <fog_fragment>
	#include <premultiplied_alpha_fragment>
	#include <dithering_fragment>
}`,vm=`uniform float size;
uniform float scale;
#include <common>
#include <color_pars_vertex>
#include <fog_pars_vertex>
#include <morphtarget_pars_vertex>
#include <logdepthbuf_pars_vertex>
#include <clipping_planes_pars_vertex>
#ifdef USE_POINTS_UV
	varying vec2 vUv;
	uniform mat3 uvTransform;
#endif
void main() {
	#ifdef USE_POINTS_UV
		vUv = ( uvTransform * vec3( uv, 1 ) ).xy;
	#endif
	#include <color_vertex>
	#include <morphcolor_vertex>
	#include <begin_vertex>
	#include <morphtarget_vertex>
	#include <project_vertex>
	gl_PointSize = size;
	#ifdef USE_SIZEATTENUATION
		bool isPerspective = isPerspectiveMatrix( projectionMatrix );
		if ( isPerspective ) gl_PointSize *= ( scale / - mvPosition.z );
	#endif
	#include <logdepthbuf_vertex>
	#include <clipping_planes_vertex>
	#include <worldpos_vertex>
	#include <fog_vertex>
}`,_m=`uniform vec3 diffuse;
uniform float opacity;
#include <common>
#include <color_pars_fragment>
#include <map_particle_pars_fragment>
#include <alphatest_pars_fragment>
#include <alphahash_pars_fragment>
#include <fog_pars_fragment>
#include <logdepthbuf_pars_fragment>
#include <clipping_planes_pars_fragment>
void main() {
	#include <clipping_planes_fragment>
	vec3 outgoingLight = vec3( 0.0 );
	vec4 diffuseColor = vec4( diffuse, opacity );
	#include <logdepthbuf_fragment>
	#include <map_particle_fragment>
	#include <color_fragment>
	#include <alphatest_fragment>
	#include <alphahash_fragment>
	outgoingLight = diffuseColor.rgb;
	#include <opaque_fragment>
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
	#include <fog_fragment>
	#include <premultiplied_alpha_fragment>
}`,Mm=`#include <common>
#include <batching_pars_vertex>
#include <fog_pars_vertex>
#include <morphtarget_pars_vertex>
#include <skinning_pars_vertex>
#include <logdepthbuf_pars_vertex>
#include <shadowmap_pars_vertex>
void main() {
	#include <batching_vertex>
	#include <beginnormal_vertex>
	#include <morphnormal_vertex>
	#include <skinbase_vertex>
	#include <skinnormal_vertex>
	#include <defaultnormal_vertex>
	#include <begin_vertex>
	#include <morphtarget_vertex>
	#include <skinning_vertex>
	#include <project_vertex>
	#include <logdepthbuf_vertex>
	#include <worldpos_vertex>
	#include <shadowmap_vertex>
	#include <fog_vertex>
}`,Am=`uniform vec3 color;
uniform float opacity;
#include <common>
#include <packing>
#include <fog_pars_fragment>
#include <bsdfs>
#include <lights_pars_begin>
#include <logdepthbuf_pars_fragment>
#include <shadowmap_pars_fragment>
#include <shadowmask_pars_fragment>
void main() {
	#include <logdepthbuf_fragment>
	gl_FragColor = vec4( color, opacity * ( 1.0 - getShadowMask() ) );
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
	#include <fog_fragment>
}`,wm=`uniform float rotation;
uniform vec2 center;
#include <common>
#include <uv_pars_vertex>
#include <fog_pars_vertex>
#include <logdepthbuf_pars_vertex>
#include <clipping_planes_pars_vertex>
void main() {
	#include <uv_vertex>
	vec4 mvPosition = modelViewMatrix * vec4( 0.0, 0.0, 0.0, 1.0 );
	vec2 scale;
	scale.x = length( vec3( modelMatrix[ 0 ].x, modelMatrix[ 0 ].y, modelMatrix[ 0 ].z ) );
	scale.y = length( vec3( modelMatrix[ 1 ].x, modelMatrix[ 1 ].y, modelMatrix[ 1 ].z ) );
	#ifndef USE_SIZEATTENUATION
		bool isPerspective = isPerspectiveMatrix( projectionMatrix );
		if ( isPerspective ) scale *= - mvPosition.z;
	#endif
	vec2 alignedPosition = ( position.xy - ( center - vec2( 0.5 ) ) ) * scale;
	vec2 rotatedPosition;
	rotatedPosition.x = cos( rotation ) * alignedPosition.x - sin( rotation ) * alignedPosition.y;
	rotatedPosition.y = sin( rotation ) * alignedPosition.x + cos( rotation ) * alignedPosition.y;
	mvPosition.xy += rotatedPosition;
	gl_Position = projectionMatrix * mvPosition;
	#include <logdepthbuf_vertex>
	#include <clipping_planes_vertex>
	#include <fog_vertex>
}`,Tm=`uniform vec3 diffuse;
uniform float opacity;
#include <common>
#include <uv_pars_fragment>
#include <map_pars_fragment>
#include <alphamap_pars_fragment>
#include <alphatest_pars_fragment>
#include <alphahash_pars_fragment>
#include <fog_pars_fragment>
#include <logdepthbuf_pars_fragment>
#include <clipping_planes_pars_fragment>
void main() {
	#include <clipping_planes_fragment>
	vec3 outgoingLight = vec3( 0.0 );
	vec4 diffuseColor = vec4( diffuse, opacity );
	#include <logdepthbuf_fragment>
	#include <map_fragment>
	#include <alphamap_fragment>
	#include <alphatest_fragment>
	#include <alphahash_fragment>
	outgoingLight = diffuseColor.rgb;
	#include <opaque_fragment>
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
	#include <fog_fragment>
}`,Ue={alphahash_fragment:jh,alphahash_pars_fragment:Kh,alphamap_fragment:Jh,alphamap_pars_fragment:Zh,alphatest_fragment:Qh,alphatest_pars_fragment:ep,aomap_fragment:tp,aomap_pars_fragment:np,batching_pars_vertex:ip,batching_vertex:sp,begin_vertex:rp,beginnormal_vertex:ap,bsdfs:op,iridescence_fragment:lp,bumpmap_pars_fragment:dp,clipping_planes_fragment:cp,clipping_planes_pars_fragment:up,clipping_planes_pars_vertex:hp,clipping_planes_vertex:pp,color_fragment:fp,color_pars_fragment:mp,color_pars_vertex:xp,color_vertex:gp,common:yp,cube_uv_reflection_fragment:Sp,defaultnormal_vertex:bp,displacementmap_pars_vertex:Cp,displacementmap_vertex:Ep,emissivemap_fragment:vp,emissivemap_pars_fragment:_p,colorspace_fragment:Mp,colorspace_pars_fragment:Ap,envmap_fragment:wp,envmap_common_pars_fragment:Tp,envmap_pars_fragment:Rp,envmap_pars_vertex:Bp,envmap_physical_pars_fragment:zp,envmap_vertex:Dp,fog_vertex:Lp,fog_pars_vertex:Ip,fog_fragment:Pp,fog_pars_fragment:Fp,gradientmap_pars_fragment:Np,lightmap_fragment:Up,lightmap_pars_fragment:Op,lights_lambert_fragment:kp,lights_lambert_pars_fragment:Hp,lights_pars_begin:Gp,lights_toon_fragment:Vp,lights_toon_pars_fragment:Wp,lights_phong_fragment:qp,lights_phong_pars_fragment:Xp,lights_physical_fragment:Yp,lights_physical_pars_fragment:$p,lights_fragment_begin:jp,lights_fragment_maps:Kp,lights_fragment_end:Jp,logdepthbuf_fragment:Zp,logdepthbuf_pars_fragment:Qp,logdepthbuf_pars_vertex:ef,logdepthbuf_vertex:tf,map_fragment:nf,map_pars_fragment:sf,map_particle_fragment:rf,map_particle_pars_fragment:af,metalnessmap_fragment:of,metalnessmap_pars_fragment:lf,morphcolor_vertex:df,morphnormal_vertex:cf,morphtarget_pars_vertex:uf,morphtarget_vertex:hf,normal_fragment_begin:pf,normal_fragment_maps:ff,normal_pars_fragment:mf,normal_pars_vertex:xf,normal_vertex:gf,normalmap_pars_fragment:yf,clearcoat_normal_fragment_begin:Sf,clearcoat_normal_fragment_maps:bf,clearcoat_pars_fragment:Cf,iridescence_pars_fragment:Ef,opaque_fragment:vf,packing:_f,premultiplied_alpha_fragment:Mf,project_vertex:Af,dithering_fragment:wf,dithering_pars_fragment:Tf,roughnessmap_fragment:Rf,roughnessmap_pars_fragment:Bf,shadowmap_pars_fragment:Df,shadowmap_pars_vertex:Lf,shadowmap_vertex:If,shadowmask_pars_fragment:Pf,skinbase_vertex:Ff,skinning_pars_vertex:Nf,skinning_vertex:Uf,skinnormal_vertex:Of,specularmap_fragment:kf,specularmap_pars_fragment:Hf,tonemapping_fragment:Gf,tonemapping_pars_fragment:zf,transmission_fragment:Vf,transmission_pars_fragment:Wf,uv_pars_fragment:qf,uv_pars_vertex:Xf,uv_vertex:Yf,worldpos_vertex:$f,background_vert:jf,background_frag:Kf,backgroundCube_vert:Jf,backgroundCube_frag:Zf,cube_vert:Qf,cube_frag:em,depth_vert:tm,depth_frag:nm,distanceRGBA_vert:im,distanceRGBA_frag:sm,equirect_vert:rm,equirect_frag:am,linedashed_vert:om,linedashed_frag:lm,meshbasic_vert:dm,meshbasic_frag:cm,meshlambert_vert:um,meshlambert_frag:hm,meshmatcap_vert:pm,meshmatcap_frag:fm,meshnormal_vert:mm,meshnormal_frag:xm,meshphong_vert:gm,meshphong_frag:ym,meshphysical_vert:Sm,meshphysical_frag:bm,meshtoon_vert:Cm,meshtoon_frag:Em,points_vert:vm,points_frag:_m,shadow_vert:Mm,shadow_frag:Am,sprite_vert:wm,sprite_frag:Tm},de={common:{diffuse:{value:new Ge(16777215)},opacity:{value:1},map:{value:null},mapTransform:{value:new Oe},alphaMap:{value:null},alphaMapTransform:{value:new Oe},alphaTest:{value:0}},specularmap:{specularMap:{value:null},specularMapTransform:{value:new Oe}},envmap:{envMap:{value:null},flipEnvMap:{value:-1},reflectivity:{value:1},ior:{value:1.5},refractionRatio:{value:.98}},aomap:{aoMap:{value:null},aoMapIntensity:{value:1},aoMapTransform:{value:new Oe}},lightmap:{lightMap:{value:null},lightMapIntensity:{value:1},lightMapTransform:{value:new Oe}},bumpmap:{bumpMap:{value:null},bumpMapTransform:{value:new Oe},bumpScale:{value:1}},normalmap:{normalMap:{value:null},normalMapTransform:{value:new Oe},normalScale:{value:new we(1,1)}},displacementmap:{displacementMap:{value:null},displacementMapTransform:{value:new Oe},displacementScale:{value:1},displacementBias:{value:0}},emissivemap:{emissiveMap:{value:null},emissiveMapTransform:{value:new Oe}},metalnessmap:{metalnessMap:{value:null},metalnessMapTransform:{value:new Oe}},roughnessmap:{roughnessMap:{value:null},roughnessMapTransform:{value:new Oe}},gradientmap:{gradientMap:{value:null}},fog:{fogDensity:{value:25e-5},fogNear:{value:1},fogFar:{value:2e3},fogColor:{value:new Ge(16777215)}},lights:{ambientLightColor:{value:[]},lightProbe:{value:[]},directionalLights:{value:[],properties:{direction:{},color:{}}},directionalLightShadows:{value:[],properties:{shadowBias:{},shadowNormalBias:{},shadowRadius:{},shadowMapSize:{}}},directionalShadowMap:{value:[]},directionalShadowMatrix:{value:[]},spotLights:{value:[],properties:{color:{},position:{},direction:{},distance:{},coneCos:{},penumbraCos:{},decay:{}}},spotLightShadows:{value:[],properties:{shadowBias:{},shadowNormalBias:{},shadowRadius:{},shadowMapSize:{}}},spotLightMap:{value:[]},spotShadowMap:{value:[]},spotLightMatrix:{value:[]},pointLights:{value:[],properties:{color:{},position:{},decay:{},distance:{}}},pointLightShadows:{value:[],properties:{shadowBias:{},shadowNormalBias:{},shadowRadius:{},shadowMapSize:{},shadowCameraNear:{},shadowCameraFar:{}}},pointShadowMap:{value:[]},pointShadowMatrix:{value:[]},hemisphereLights:{value:[],properties:{direction:{},skyColor:{},groundColor:{}}},rectAreaLights:{value:[],properties:{color:{},position:{},width:{},height:{}}},ltc_1:{value:null},ltc_2:{value:null}},points:{diffuse:{value:new Ge(16777215)},opacity:{value:1},size:{value:1},scale:{value:1},map:{value:null},alphaMap:{value:null},alphaMapTransform:{value:new Oe},alphaTest:{value:0},uvTransform:{value:new Oe}},sprite:{diffuse:{value:new Ge(16777215)},opacity:{value:1},center:{value:new we(.5,.5)},rotation:{value:0},map:{value:null},mapTransform:{value:new Oe},alphaMap:{value:null},alphaMapTransform:{value:new Oe},alphaTest:{value:0}}},cn={basic:{uniforms:Dt([de.common,de.specularmap,de.envmap,de.aomap,de.lightmap,de.fog]),vertexShader:Ue.meshbasic_vert,fragmentShader:Ue.meshbasic_frag},lambert:{uniforms:Dt([de.common,de.specularmap,de.envmap,de.aomap,de.lightmap,de.emissivemap,de.bumpmap,de.normalmap,de.displacementmap,de.fog,de.lights,{emissive:{value:new Ge(0)}}]),vertexShader:Ue.meshlambert_vert,fragmentShader:Ue.meshlambert_frag},phong:{uniforms:Dt([de.common,de.specularmap,de.envmap,de.aomap,de.lightmap,de.emissivemap,de.bumpmap,de.normalmap,de.displacementmap,de.fog,de.lights,{emissive:{value:new Ge(0)},specular:{value:new Ge(1118481)},shininess:{value:30}}]),vertexShader:Ue.meshphong_vert,fragmentShader:Ue.meshphong_frag},standard:{uniforms:Dt([de.common,de.envmap,de.aomap,de.lightmap,de.emissivemap,de.bumpmap,de.normalmap,de.displacementmap,de.roughnessmap,de.metalnessmap,de.fog,de.lights,{emissive:{value:new Ge(0)},roughness:{value:1},metalness:{value:0},envMapIntensity:{value:1}}]),vertexShader:Ue.meshphysical_vert,fragmentShader:Ue.meshphysical_frag},toon:{uniforms:Dt([de.common,de.aomap,de.lightmap,de.emissivemap,de.bumpmap,de.normalmap,de.displacementmap,de.gradientmap,de.fog,de.lights,{emissive:{value:new Ge(0)}}]),vertexShader:Ue.meshtoon_vert,fragmentShader:Ue.meshtoon_frag},matcap:{uniforms:Dt([de.common,de.bumpmap,de.normalmap,de.displacementmap,de.fog,{matcap:{value:null}}]),vertexShader:Ue.meshmatcap_vert,fragmentShader:Ue.meshmatcap_frag},points:{uniforms:Dt([de.points,de.fog]),vertexShader:Ue.points_vert,fragmentShader:Ue.points_frag},dashed:{uniforms:Dt([de.common,de.fog,{scale:{value:1},dashSize:{value:1},totalSize:{value:2}}]),vertexShader:Ue.linedashed_vert,fragmentShader:Ue.linedashed_frag},depth:{uniforms:Dt([de.common,de.displacementmap]),vertexShader:Ue.depth_vert,fragmentShader:Ue.depth_frag},normal:{uniforms:Dt([de.common,de.bumpmap,de.normalmap,de.displacementmap,{opacity:{value:1}}]),vertexShader:Ue.meshnormal_vert,fragmentShader:Ue.meshnormal_frag},sprite:{uniforms:Dt([de.sprite,de.fog]),vertexShader:Ue.sprite_vert,fragmentShader:Ue.sprite_frag},background:{uniforms:{uvTransform:{value:new Oe},t2D:{value:null},backgroundIntensity:{value:1}},vertexShader:Ue.background_vert,fragmentShader:Ue.background_frag},backgroundCube:{uniforms:{envMap:{value:null},flipEnvMap:{value:-1},backgroundBlurriness:{value:0},backgroundIntensity:{value:1}},vertexShader:Ue.backgroundCube_vert,fragmentShader:Ue.backgroundCube_frag},cube:{uniforms:{tCube:{value:null},tFlip:{value:-1},opacity:{value:1}},vertexShader:Ue.cube_vert,fragmentShader:Ue.cube_frag},equirect:{uniforms:{tEquirect:{value:null}},vertexShader:Ue.equirect_vert,fragmentShader:Ue.equirect_frag},distanceRGBA:{uniforms:Dt([de.common,de.displacementmap,{referencePosition:{value:new L},nearDistance:{value:1},farDistance:{value:1e3}}]),vertexShader:Ue.distanceRGBA_vert,fragmentShader:Ue.distanceRGBA_frag},shadow:{uniforms:Dt([de.lights,de.fog,{color:{value:new Ge(0)},opacity:{value:1}}]),vertexShader:Ue.shadow_vert,fragmentShader:Ue.shadow_frag}};cn.physical={uniforms:Dt([cn.standard.uniforms,{clearcoat:{value:0},clearcoatMap:{value:null},clearcoatMapTransform:{value:new Oe},clearcoatNormalMap:{value:null},clearcoatNormalMapTransform:{value:new Oe},clearcoatNormalScale:{value:new we(1,1)},clearcoatRoughness:{value:0},clearcoatRoughnessMap:{value:null},clearcoatRoughnessMapTransform:{value:new Oe},iridescence:{value:0},iridescenceMap:{value:null},iridescenceMapTransform:{value:new Oe},iridescenceIOR:{value:1.3},iridescenceThicknessMinimum:{value:100},iridescenceThicknessMaximum:{value:400},iridescenceThicknessMap:{value:null},iridescenceThicknessMapTransform:{value:new Oe},sheen:{value:0},sheenColor:{value:new Ge(0)},sheenColorMap:{value:null},sheenColorMapTransform:{value:new Oe},sheenRoughness:{value:1},sheenRoughnessMap:{value:null},sheenRoughnessMapTransform:{value:new Oe},transmission:{value:0},transmissionMap:{value:null},transmissionMapTransform:{value:new Oe},transmissionSamplerSize:{value:new we},transmissionSamplerMap:{value:null},thickness:{value:0},thicknessMap:{value:null},thicknessMapTransform:{value:new Oe},attenuationDistance:{value:0},attenuationColor:{value:new Ge(0)},specularColor:{value:new Ge(1,1,1)},specularColorMap:{value:null},specularColorMapTransform:{value:new Oe},specularIntensity:{value:1},specularIntensityMap:{value:null},specularIntensityMapTransform:{value:new Oe},anisotropyVector:{value:new we},anisotropyMap:{value:null},anisotropyMapTransform:{value:new Oe}}]),vertexShader:Ue.meshphysical_vert,fragmentShader:Ue.meshphysical_frag};var Vs={r:0,b:0,g:0};function Rm(i,e,t,n,s,r,a){let o=new Ge(0),l=r===!0?0:1,d,c,h=null,u=0,p=null;function x(m,f){let _=!1,y=f.isScene===!0?f.background:null;y&&y.isTexture&&(y=(f.backgroundBlurriness>0?t:e).get(y)),y===null?g(o,l):y&&y.isColor&&(g(y,1),_=!0);let M=i.xr.getEnvironmentBlendMode();M==="additive"?n.buffers.color.setClear(0,0,0,1,a):M==="alpha-blend"&&n.buffers.color.setClear(0,0,0,0,a),(i.autoClear||_)&&i.clear(i.autoClearColor,i.autoClearDepth,i.autoClearStencil),y&&(y.isCubeTexture||y.mapping===vr)?(c===void 0&&(c=new tt(new hn(1,1,1),new an({name:"BackgroundCubeMaterial",uniforms:ki(cn.backgroundCube.uniforms),vertexShader:cn.backgroundCube.vertexShader,fragmentShader:cn.backgroundCube.fragmentShader,side:kt,depthTest:!1,depthWrite:!1,fog:!1})),c.geometry.deleteAttribute("normal"),c.geometry.deleteAttribute("uv"),c.onBeforeRender=function(B,T,A){this.matrixWorld.copyPosition(A.matrixWorld)},Object.defineProperty(c.material,"envMap",{get:function(){return this.uniforms.envMap.value}}),s.update(c)),c.material.uniforms.envMap.value=y,c.material.uniforms.flipEnvMap.value=y.isCubeTexture&&y.isRenderTargetTexture===!1?-1:1,c.material.uniforms.backgroundBlurriness.value=f.backgroundBlurriness,c.material.uniforms.backgroundIntensity.value=f.backgroundIntensity,c.material.toneMapped=je.getTransfer(y.colorSpace)!==et,(h!==y||u!==y.version||p!==i.toneMapping)&&(c.material.needsUpdate=!0,h=y,u=y.version,p=i.toneMapping),c.layers.enableAll(),m.unshift(c,c.geometry,c.material,0,0,null)):y&&y.isTexture&&(d===void 0&&(d=new tt(new os(2,2),new an({name:"BackgroundMaterial",uniforms:ki(cn.background.uniforms),vertexShader:cn.background.vertexShader,fragmentShader:cn.background.fragmentShader,side:Fn,depthTest:!1,depthWrite:!1,fog:!1})),d.geometry.deleteAttribute("normal"),Object.defineProperty(d.material,"map",{get:function(){return this.uniforms.t2D.value}}),s.update(d)),d.material.uniforms.t2D.value=y,d.material.uniforms.backgroundIntensity.value=f.backgroundIntensity,d.material.toneMapped=je.getTransfer(y.colorSpace)!==et,y.matrixAutoUpdate===!0&&y.updateMatrix(),d.material.uniforms.uvTransform.value.copy(y.matrix),(h!==y||u!==y.version||p!==i.toneMapping)&&(d.material.needsUpdate=!0,h=y,u=y.version,p=i.toneMapping),d.layers.enableAll(),m.unshift(d,d.geometry,d.material,0,0,null))}function g(m,f){m.getRGB(Vs,Ud(i)),n.buffers.color.setClear(Vs.r,Vs.g,Vs.b,f,a)}return{getClearColor:function(){return o},setClearColor:function(m,f=1){o.set(m),l=f,g(o,l)},getClearAlpha:function(){return l},setClearAlpha:function(m){l=m,g(o,l)},render:x}}function Bm(i,e,t,n){let s=i.getParameter(i.MAX_VERTEX_ATTRIBS),r=n.isWebGL2?null:e.get("OES_vertex_array_object"),a=n.isWebGL2||r!==null,o={},l=m(null),d=l,c=!1;function h(D,P,V,Y,X){let q=!1;if(a){let Z=g(Y,V,P);d!==Z&&(d=Z,p(d.object)),q=f(D,Y,V,X),q&&_(D,Y,V,X)}else{let Z=P.wireframe===!0;(d.geometry!==Y.id||d.program!==V.id||d.wireframe!==Z)&&(d.geometry=Y.id,d.program=V.id,d.wireframe=Z,q=!0)}X!==null&&t.update(X,i.ELEMENT_ARRAY_BUFFER),(q||c)&&(c=!1,H(D,P,V,Y),X!==null&&i.bindBuffer(i.ELEMENT_ARRAY_BUFFER,t.get(X).buffer))}function u(){return n.isWebGL2?i.createVertexArray():r.createVertexArrayOES()}function p(D){return n.isWebGL2?i.bindVertexArray(D):r.bindVertexArrayOES(D)}function x(D){return n.isWebGL2?i.deleteVertexArray(D):r.deleteVertexArrayOES(D)}function g(D,P,V){let Y=V.wireframe===!0,X=o[D.id];X===void 0&&(X={},o[D.id]=X);let q=X[P.id];q===void 0&&(q={},X[P.id]=q);let Z=q[Y];return Z===void 0&&(Z=m(u()),q[Y]=Z),Z}function m(D){let P=[],V=[],Y=[];for(let X=0;X<s;X++)P[X]=0,V[X]=0,Y[X]=0;return{geometry:null,program:null,wireframe:!1,newAttributes:P,enabledAttributes:V,attributeDivisors:Y,object:D,attributes:{},index:null}}function f(D,P,V,Y){let X=d.attributes,q=P.attributes,Z=0,te=V.getAttributes();for(let he in te)if(te[he].location>=0){let j=X[he],ue=q[he];if(ue===void 0&&(he==="instanceMatrix"&&D.instanceMatrix&&(ue=D.instanceMatrix),he==="instanceColor"&&D.instanceColor&&(ue=D.instanceColor)),j===void 0||j.attribute!==ue||ue&&j.data!==ue.data)return!0;Z++}return d.attributesNum!==Z||d.index!==Y}function _(D,P,V,Y){let X={},q=P.attributes,Z=0,te=V.getAttributes();for(let he in te)if(te[he].location>=0){let j=q[he];j===void 0&&(he==="instanceMatrix"&&D.instanceMatrix&&(j=D.instanceMatrix),he==="instanceColor"&&D.instanceColor&&(j=D.instanceColor));let ue={};ue.attribute=j,j&&j.data&&(ue.data=j.data),X[he]=ue,Z++}d.attributes=X,d.attributesNum=Z,d.index=Y}function y(){let D=d.newAttributes;for(let P=0,V=D.length;P<V;P++)D[P]=0}function M(D){B(D,0)}function B(D,P){let V=d.newAttributes,Y=d.enabledAttributes,X=d.attributeDivisors;V[D]=1,Y[D]===0&&(i.enableVertexAttribArray(D),Y[D]=1),X[D]!==P&&((n.isWebGL2?i:e.get("ANGLE_instanced_arrays"))[n.isWebGL2?"vertexAttribDivisor":"vertexAttribDivisorANGLE"](D,P),X[D]=P)}function T(){let D=d.newAttributes,P=d.enabledAttributes;for(let V=0,Y=P.length;V<Y;V++)P[V]!==D[V]&&(i.disableVertexAttribArray(V),P[V]=0)}function A(D,P,V,Y,X,q,Z){Z===!0?i.vertexAttribIPointer(D,P,V,X,q):i.vertexAttribPointer(D,P,V,Y,X,q)}function H(D,P,V,Y){if(n.isWebGL2===!1&&(D.isInstancedMesh||Y.isInstancedBufferGeometry)&&e.get("ANGLE_instanced_arrays")===null)return;y();let X=Y.attributes,q=V.getAttributes(),Z=P.defaultAttributeValues;for(let te in q){let he=q[te];if(he.location>=0){let z=X[te];if(z===void 0&&(te==="instanceMatrix"&&D.instanceMatrix&&(z=D.instanceMatrix),te==="instanceColor"&&D.instanceColor&&(z=D.instanceColor)),z!==void 0){let j=z.normalized,ue=z.itemSize,Se=t.get(z);if(Se===void 0)continue;let ge=Se.buffer,De=Se.type,Le=Se.bytesPerElement,_e=n.isWebGL2===!0&&(De===i.INT||De===i.UNSIGNED_INT||z.gpuType===_d);if(z.isInterleavedBufferAttribute){let We=z.data,F=We.stride,pt=z.offset;if(We.isInstancedInterleavedBuffer){for(let Ee=0;Ee<he.locationSize;Ee++)B(he.location+Ee,We.meshPerAttribute);D.isInstancedMesh!==!0&&Y._maxInstanceCount===void 0&&(Y._maxInstanceCount=We.meshPerAttribute*We.count)}else for(let Ee=0;Ee<he.locationSize;Ee++)M(he.location+Ee);i.bindBuffer(i.ARRAY_BUFFER,ge);for(let Ee=0;Ee<he.locationSize;Ee++)A(he.location+Ee,ue/he.locationSize,De,j,F*Le,(pt+ue/he.locationSize*Ee)*Le,_e)}else{if(z.isInstancedBufferAttribute){for(let We=0;We<he.locationSize;We++)B(he.location+We,z.meshPerAttribute);D.isInstancedMesh!==!0&&Y._maxInstanceCount===void 0&&(Y._maxInstanceCount=z.meshPerAttribute*z.count)}else for(let We=0;We<he.locationSize;We++)M(he.location+We);i.bindBuffer(i.ARRAY_BUFFER,ge);for(let We=0;We<he.locationSize;We++)A(he.location+We,ue/he.locationSize,De,j,ue*Le,ue/he.locationSize*We*Le,_e)}}else if(Z!==void 0){let j=Z[te];if(j!==void 0)switch(j.length){case 2:i.vertexAttrib2fv(he.location,j);break;case 3:i.vertexAttrib3fv(he.location,j);break;case 4:i.vertexAttrib4fv(he.location,j);break;default:i.vertexAttrib1fv(he.location,j)}}}}T()}function b(){W();for(let D in o){let P=o[D];for(let V in P){let Y=P[V];for(let X in Y)x(Y[X].object),delete Y[X];delete P[V]}delete o[D]}}function v(D){if(o[D.id]===void 0)return;let P=o[D.id];for(let V in P){let Y=P[V];for(let X in Y)x(Y[X].object),delete Y[X];delete P[V]}delete o[D.id]}function k(D){for(let P in o){let V=o[P];if(V[D.id]===void 0)continue;let Y=V[D.id];for(let X in Y)x(Y[X].object),delete Y[X];delete V[D.id]}}function W(){ie(),c=!0,d!==l&&(d=l,p(d.object))}function ie(){l.geometry=null,l.program=null,l.wireframe=!1}return{setup:h,reset:W,resetDefaultState:ie,dispose:b,releaseStatesOfGeometry:v,releaseStatesOfProgram:k,initAttributes:y,enableAttribute:M,disableUnusedAttributes:T}}function Dm(i,e,t,n){let s=n.isWebGL2,r;function a(c){r=c}function o(c,h){i.drawArrays(r,c,h),t.update(h,r,1)}function l(c,h,u){if(u===0)return;let p,x;if(s)p=i,x="drawArraysInstanced";else if(p=e.get("ANGLE_instanced_arrays"),x="drawArraysInstancedANGLE",p===null){console.error("THREE.WebGLBufferRenderer: using THREE.InstancedBufferGeometry but hardware does not support extension ANGLE_instanced_arrays.");return}p[x](r,c,h,u),t.update(h,r,u)}function d(c,h,u){if(u===0)return;let p=e.get("WEBGL_multi_draw");if(p===null)for(let x=0;x<u;x++)this.render(c[x],h[x]);else{p.multiDrawArraysWEBGL(r,c,0,h,0,u);let x=0;for(let g=0;g<u;g++)x+=h[g];t.update(x,r,1)}}this.setMode=a,this.render=o,this.renderInstances=l,this.renderMultiDraw=d}function Lm(i,e,t){let n;function s(){if(n!==void 0)return n;if(e.has("EXT_texture_filter_anisotropic")===!0){let A=e.get("EXT_texture_filter_anisotropic");n=i.getParameter(A.MAX_TEXTURE_MAX_ANISOTROPY_EXT)}else n=0;return n}function r(A){if(A==="highp"){if(i.getShaderPrecisionFormat(i.VERTEX_SHADER,i.HIGH_FLOAT).precision>0&&i.getShaderPrecisionFormat(i.FRAGMENT_SHADER,i.HIGH_FLOAT).precision>0)return"highp";A="mediump"}return A==="mediump"&&i.getShaderPrecisionFormat(i.VERTEX_SHADER,i.MEDIUM_FLOAT).precision>0&&i.getShaderPrecisionFormat(i.FRAGMENT_SHADER,i.MEDIUM_FLOAT).precision>0?"mediump":"lowp"}let a=typeof WebGL2RenderingContext<"u"&&i.constructor.name==="WebGL2RenderingContext",o=t.precision!==void 0?t.precision:"highp",l=r(o);l!==o&&(console.warn("THREE.WebGLRenderer:",o,"not supported, using",l,"instead."),o=l);let d=a||e.has("WEBGL_draw_buffers"),c=t.logarithmicDepthBuffer===!0,h=i.getParameter(i.MAX_TEXTURE_IMAGE_UNITS),u=i.getParameter(i.MAX_VERTEX_TEXTURE_IMAGE_UNITS),p=i.getParameter(i.MAX_TEXTURE_SIZE),x=i.getParameter(i.MAX_CUBE_MAP_TEXTURE_SIZE),g=i.getParameter(i.MAX_VERTEX_ATTRIBS),m=i.getParameter(i.MAX_VERTEX_UNIFORM_VECTORS),f=i.getParameter(i.MAX_VARYING_VECTORS),_=i.getParameter(i.MAX_FRAGMENT_UNIFORM_VECTORS),y=u>0,M=a||e.has("OES_texture_float"),B=y&&M,T=a?i.getParameter(i.MAX_SAMPLES):0;return{isWebGL2:a,drawBuffers:d,getMaxAnisotropy:s,getMaxPrecision:r,precision:o,logarithmicDepthBuffer:c,maxTextures:h,maxVertexTextures:u,maxTextureSize:p,maxCubemapSize:x,maxAttributes:g,maxVertexUniforms:m,maxVaryings:f,maxFragmentUniforms:_,vertexTextures:y,floatFragmentTextures:M,floatVertexTextures:B,maxSamples:T}}function Im(i){let e=this,t=null,n=0,s=!1,r=!1,a=new tn,o=new Oe,l={value:null,needsUpdate:!1};this.uniform=l,this.numPlanes=0,this.numIntersection=0,this.init=function(h,u){let p=h.length!==0||u||n!==0||s;return s=u,n=h.length,p},this.beginShadows=function(){r=!0,c(null)},this.endShadows=function(){r=!1},this.setGlobalState=function(h,u){t=c(h,u,0)},this.setState=function(h,u,p){let x=h.clippingPlanes,g=h.clipIntersection,m=h.clipShadows,f=i.get(h);if(!s||x===null||x.length===0||r&&!m)r?c(null):d();else{let _=r?0:n,y=_*4,M=f.clippingState||null;l.value=M,M=c(x,u,y,p);for(let B=0;B!==y;++B)M[B]=t[B];f.clippingState=M,this.numIntersection=g?this.numPlanes:0,this.numPlanes+=_}};function d(){l.value!==t&&(l.value=t,l.needsUpdate=n>0),e.numPlanes=n,e.numIntersection=0}function c(h,u,p,x){let g=h!==null?h.length:0,m=null;if(g!==0){if(m=l.value,x!==!0||m===null){let f=p+g*4,_=u.matrixWorldInverse;o.getNormalMatrix(_),(m===null||m.length<f)&&(m=new Float32Array(f));for(let y=0,M=p;y!==g;++y,M+=4)a.copy(h[y]).applyMatrix4(_,o),a.normal.toArray(m,M),m[M+3]=a.constant}l.value=m,l.needsUpdate=!0}return e.numPlanes=g,e.numIntersection=0,m}}function Pm(i){let e=new WeakMap;function t(a,o){return o===Ma?a.mapping=Fi:o===Aa&&(a.mapping=Ni),a}function n(a){if(a&&a.isTexture){let o=a.mapping;if(o===Ma||o===Aa)if(e.has(a)){let l=e.get(a).texture;return t(l,a.mapping)}else{let l=a.image;if(l&&l.height>0){let d=new Ia(l.height/2);return d.fromEquirectangularTexture(i,a),e.set(a,d),a.addEventListener("dispose",s),t(d.texture,a.mapping)}else return null}}return a}function s(a){let o=a.target;o.removeEventListener("dispose",s);let l=e.get(o);l!==void 0&&(e.delete(o),l.dispose())}function r(){e=new WeakMap}return{get:n,dispose:r}}var Hi=class extends lr{constructor(e=-1,t=1,n=1,s=-1,r=.1,a=2e3){super(),this.isOrthographicCamera=!0,this.type="OrthographicCamera",this.zoom=1,this.view=null,this.left=e,this.right=t,this.top=n,this.bottom=s,this.near=r,this.far=a,this.updateProjectionMatrix()}copy(e,t){return super.copy(e,t),this.left=e.left,this.right=e.right,this.top=e.top,this.bottom=e.bottom,this.near=e.near,this.far=e.far,this.zoom=e.zoom,this.view=e.view===null?null:Object.assign({},e.view),this}setViewOffset(e,t,n,s,r,a){this.view===null&&(this.view={enabled:!0,fullWidth:1,fullHeight:1,offsetX:0,offsetY:0,width:1,height:1}),this.view.enabled=!0,this.view.fullWidth=e,this.view.fullHeight=t,this.view.offsetX=n,this.view.offsetY=s,this.view.width=r,this.view.height=a,this.updateProjectionMatrix()}clearViewOffset(){this.view!==null&&(this.view.enabled=!1),this.updateProjectionMatrix()}updateProjectionMatrix(){let e=(this.right-this.left)/(2*this.zoom),t=(this.top-this.bottom)/(2*this.zoom),n=(this.right+this.left)/2,s=(this.top+this.bottom)/2,r=n-e,a=n+e,o=s+t,l=s-t;if(this.view!==null&&this.view.enabled){let d=(this.right-this.left)/this.view.fullWidth/this.zoom,c=(this.top-this.bottom)/this.view.fullHeight/this.zoom;r+=d*this.view.offsetX,a=r+d*this.view.width,o-=c*this.view.offsetY,l=o-c*this.view.height}this.projectionMatrix.makeOrthographic(r,a,o,l,this.near,this.far,this.coordinateSystem),this.projectionMatrixInverse.copy(this.projectionMatrix).invert()}toJSON(e){let t=super.toJSON(e);return t.object.zoom=this.zoom,t.object.left=this.left,t.object.right=this.right,t.object.top=this.top,t.object.bottom=this.bottom,t.object.near=this.near,t.object.far=this.far,this.view!==null&&(t.object.view=Object.assign({},this.view)),t}},Bi=4,Yl=[.125,.215,.35,.446,.526,.582],$n=20,xa=new Hi,$l=new Ge,ga=null,ya=0,Sa=0,Xn=(1+Math.sqrt(5))/2,Ai=1/Xn,jl=[new L(1,1,1),new L(-1,1,1),new L(1,1,-1),new L(-1,1,-1),new L(0,Xn,Ai),new L(0,Xn,-Ai),new L(Ai,0,Xn),new L(-Ai,0,Xn),new L(Xn,Ai,0),new L(-Xn,Ai,0)],cr=class{constructor(e){this._renderer=e,this._pingPongRenderTarget=null,this._lodMax=0,this._cubeSize=0,this._lodPlanes=[],this._sizeLods=[],this._sigmas=[],this._blurMaterial=null,this._cubemapMaterial=null,this._equirectMaterial=null,this._compileMaterial(this._blurMaterial)}fromScene(e,t=0,n=.1,s=100){ga=this._renderer.getRenderTarget(),ya=this._renderer.getActiveCubeFace(),Sa=this._renderer.getActiveMipmapLevel(),this._setSize(256);let r=this._allocateTargets();return r.depthBuffer=!0,this._sceneToCubeUV(e,n,s,r),t>0&&this._blur(r,0,0,t),this._applyPMREM(r),this._cleanup(r),r}fromEquirectangular(e,t=null){return this._fromTexture(e,t)}fromCubemap(e,t=null){return this._fromTexture(e,t)}compileCubemapShader(){this._cubemapMaterial===null&&(this._cubemapMaterial=Zl(),this._compileMaterial(this._cubemapMaterial))}compileEquirectangularShader(){this._equirectMaterial===null&&(this._equirectMaterial=Jl(),this._compileMaterial(this._equirectMaterial))}dispose(){this._dispose(),this._cubemapMaterial!==null&&this._cubemapMaterial.dispose(),this._equirectMaterial!==null&&this._equirectMaterial.dispose()}_setSize(e){this._lodMax=Math.floor(Math.log2(e)),this._cubeSize=Math.pow(2,this._lodMax)}_dispose(){this._blurMaterial!==null&&this._blurMaterial.dispose(),this._pingPongRenderTarget!==null&&this._pingPongRenderTarget.dispose();for(let e=0;e<this._lodPlanes.length;e++)this._lodPlanes[e].dispose()}_cleanup(e){this._renderer.setRenderTarget(ga,ya,Sa),e.scissorTest=!1,Ws(e,0,0,e.width,e.height)}_fromTexture(e,t){e.mapping===Fi||e.mapping===Ni?this._setSize(e.image.length===0?16:e.image[0].width||e.image[0].image.width):this._setSize(e.image.width/4),ga=this._renderer.getRenderTarget(),ya=this._renderer.getActiveCubeFace(),Sa=this._renderer.getActiveMipmapLevel();let n=t||this._allocateTargets();return this._textureToCubeUV(e,n),this._applyPMREM(n),this._cleanup(n),n}_allocateTargets(){let e=3*Math.max(this._cubeSize,112),t=4*this._cubeSize,n={magFilter:gt,minFilter:gt,generateMipmaps:!1,type:ns,format:yt,colorSpace:sn,depthBuffer:!1},s=Kl(e,t,n);if(this._pingPongRenderTarget===null||this._pingPongRenderTarget.width!==e||this._pingPongRenderTarget.height!==t){this._pingPongRenderTarget!==null&&this._dispose(),this._pingPongRenderTarget=Kl(e,t,n);let{_lodMax:r}=this;({sizeLods:this._sizeLods,lodPlanes:this._lodPlanes,sigmas:this._sigmas}=Fm(r)),this._blurMaterial=Nm(r,e,t)}return s}_compileMaterial(e){let t=new tt(this._lodPlanes[0],e);this._renderer.compile(t,xa)}_sceneToCubeUV(e,t,n,s){let o=new Lt(90,1,t,n),l=[1,-1,1,1,1,1],d=[1,1,1,-1,-1,-1],c=this._renderer,h=c.autoClear,u=c.toneMapping;c.getClearColor($l),c.toneMapping=Pn,c.autoClear=!1;let p=new Ht({name:"PMREM.Background",side:kt,depthWrite:!1,depthTest:!1}),x=new tt(new hn,p),g=!1,m=e.background;m?m.isColor&&(p.color.copy(m),e.background=null,g=!0):(p.color.copy($l),g=!0);for(let f=0;f<6;f++){let _=f%3;_===0?(o.up.set(0,l[f],0),o.lookAt(d[f],0,0)):_===1?(o.up.set(0,0,l[f]),o.lookAt(0,d[f],0)):(o.up.set(0,l[f],0),o.lookAt(0,0,d[f]));let y=this._cubeSize;Ws(s,_*y,f>2?y:0,y,y),c.setRenderTarget(s),g&&c.render(x,o),c.render(e,o)}x.geometry.dispose(),x.material.dispose(),c.toneMapping=u,c.autoClear=h,e.background=m}_textureToCubeUV(e,t){let n=this._renderer,s=e.mapping===Fi||e.mapping===Ni;s?(this._cubemapMaterial===null&&(this._cubemapMaterial=Zl()),this._cubemapMaterial.uniforms.flipEnvMap.value=e.isRenderTargetTexture===!1?-1:1):this._equirectMaterial===null&&(this._equirectMaterial=Jl());let r=s?this._cubemapMaterial:this._equirectMaterial,a=new tt(this._lodPlanes[0],r),o=r.uniforms;o.envMap.value=e;let l=this._cubeSize;Ws(t,0,0,3*l,2*l),n.setRenderTarget(t),n.render(a,xa)}_applyPMREM(e){let t=this._renderer,n=t.autoClear;t.autoClear=!1;for(let s=1;s<this._lodPlanes.length;s++){let r=Math.sqrt(this._sigmas[s]*this._sigmas[s]-this._sigmas[s-1]*this._sigmas[s-1]),a=jl[(s-1)%jl.length];this._blur(e,s-1,s,r,a)}t.autoClear=n}_blur(e,t,n,s,r){let a=this._pingPongRenderTarget;this._halfBlur(e,a,t,n,s,"latitudinal",r),this._halfBlur(a,e,n,n,s,"longitudinal",r)}_halfBlur(e,t,n,s,r,a,o){let l=this._renderer,d=this._blurMaterial;a!=="latitudinal"&&a!=="longitudinal"&&console.error("blur direction must be either latitudinal or longitudinal!");let c=3,h=new tt(this._lodPlanes[s],d),u=d.uniforms,p=this._sizeLods[n]-1,x=isFinite(r)?Math.PI/(2*p):2*Math.PI/(2*$n-1),g=r/x,m=isFinite(r)?1+Math.floor(c*g):$n;m>$n&&console.warn(`sigmaRadians, ${r}, is too large and will clip, as it requested ${m} samples when the maximum is set to ${$n}`);let f=[],_=0;for(let A=0;A<$n;++A){let H=A/g,b=Math.exp(-H*H/2);f.push(b),A===0?_+=b:A<m&&(_+=2*b)}for(let A=0;A<f.length;A++)f[A]=f[A]/_;u.envMap.value=e.texture,u.samples.value=m,u.weights.value=f,u.latitudinal.value=a==="latitudinal",o&&(u.poleAxis.value=o);let{_lodMax:y}=this;u.dTheta.value=x,u.mipInt.value=y-n;let M=this._sizeLods[s],B=3*M*(s>y-Bi?s-y+Bi:0),T=4*(this._cubeSize-M);Ws(t,B,T,3*M,2*M),l.setRenderTarget(t),l.render(h,xa)}};function Fm(i){let e=[],t=[],n=[],s=i,r=i-Bi+1+Yl.length;for(let a=0;a<r;a++){let o=Math.pow(2,s);t.push(o);let l=1/o;a>i-Bi?l=Yl[a-i+Bi-1]:a===0&&(l=0),n.push(l);let d=1/(o-2),c=-d,h=1+d,u=[c,c,h,c,h,h,c,c,h,h,c,h],p=6,x=6,g=3,m=2,f=1,_=new Float32Array(g*x*p),y=new Float32Array(m*x*p),M=new Float32Array(f*x*p);for(let T=0;T<p;T++){let A=T%3*2/3-1,H=T>2?0:-1,b=[A,H,0,A+2/3,H,0,A+2/3,H+1,0,A,H,0,A+2/3,H+1,0,A,H+1,0];_.set(b,g*x*T),y.set(u,m*x*T);let v=[T,T,T,T,T,T];M.set(v,f*x*T)}let B=new At;B.setAttribute("position",new st(_,g)),B.setAttribute("uv",new st(y,m)),B.setAttribute("faceIndex",new st(M,f)),e.push(B),s>Bi&&s--}return{lodPlanes:e,sizeLods:t,sigmas:n}}function Kl(i,e,t){let n=new rn(i,e,t);return n.texture.mapping=vr,n.texture.name="PMREM.cubeUv",n.scissorTest=!0,n}function Ws(i,e,t,n,s){i.viewport.set(e,t,n,s),i.scissor.set(e,t,n,s)}function Nm(i,e,t){let n=new Float32Array($n),s=new L(0,1,0);return new an({name:"SphericalGaussianBlur",defines:{n:$n,CUBEUV_TEXEL_WIDTH:1/e,CUBEUV_TEXEL_HEIGHT:1/t,CUBEUV_MAX_MIP:`${i}.0`},uniforms:{envMap:{value:null},samples:{value:1},weights:{value:n},latitudinal:{value:!1},dTheta:{value:0},mipInt:{value:0},poleAxis:{value:s}},vertexShader:ho(),fragmentShader:`

			precision mediump float;
			precision mediump int;

			varying vec3 vOutputDirection;

			uniform sampler2D envMap;
			uniform int samples;
			uniform float weights[ n ];
			uniform bool latitudinal;
			uniform float dTheta;
			uniform float mipInt;
			uniform vec3 poleAxis;

			#define ENVMAP_TYPE_CUBE_UV
			#include <cube_uv_reflection_fragment>

			vec3 getSample( float theta, vec3 axis ) {

				float cosTheta = cos( theta );
				// Rodrigues' axis-angle rotation
				vec3 sampleDirection = vOutputDirection * cosTheta
					+ cross( axis, vOutputDirection ) * sin( theta )
					+ axis * dot( axis, vOutputDirection ) * ( 1.0 - cosTheta );

				return bilinearCubeUV( envMap, sampleDirection, mipInt );

			}

			void main() {

				vec3 axis = latitudinal ? poleAxis : cross( poleAxis, vOutputDirection );

				if ( all( equal( axis, vec3( 0.0 ) ) ) ) {

					axis = vec3( vOutputDirection.z, 0.0, - vOutputDirection.x );

				}

				axis = normalize( axis );

				gl_FragColor = vec4( 0.0, 0.0, 0.0, 1.0 );
				gl_FragColor.rgb += weights[ 0 ] * getSample( 0.0, axis );

				for ( int i = 1; i < n; i++ ) {

					if ( i >= samples ) {

						break;

					}

					float theta = dTheta * float( i );
					gl_FragColor.rgb += weights[ i ] * getSample( -1.0 * theta, axis );
					gl_FragColor.rgb += weights[ i ] * getSample( theta, axis );

				}

			}
		`,blending:In,depthTest:!1,depthWrite:!1})}function Jl(){return new an({name:"EquirectangularToCubeUV",uniforms:{envMap:{value:null}},vertexShader:ho(),fragmentShader:`

			precision mediump float;
			precision mediump int;

			varying vec3 vOutputDirection;

			uniform sampler2D envMap;

			#include <common>

			void main() {

				vec3 outputDirection = normalize( vOutputDirection );
				vec2 uv = equirectUv( outputDirection );

				gl_FragColor = vec4( texture2D ( envMap, uv ).rgb, 1.0 );

			}
		`,blending:In,depthTest:!1,depthWrite:!1})}function Zl(){return new an({name:"CubemapToCubeUV",uniforms:{envMap:{value:null},flipEnvMap:{value:-1}},vertexShader:ho(),fragmentShader:`

			precision mediump float;
			precision mediump int;

			uniform float flipEnvMap;

			varying vec3 vOutputDirection;

			uniform samplerCube envMap;

			void main() {

				gl_FragColor = textureCube( envMap, vec3( flipEnvMap * vOutputDirection.x, vOutputDirection.yz ) );

			}
		`,blending:In,depthTest:!1,depthWrite:!1})}function ho(){return`

		precision mediump float;
		precision mediump int;

		attribute float faceIndex;

		varying vec3 vOutputDirection;

		// RH coordinate system; PMREM face-indexing convention
		vec3 getDirection( vec2 uv, float face ) {

			uv = 2.0 * uv - 1.0;

			vec3 direction = vec3( uv, 1.0 );

			if ( face == 0.0 ) {

				direction = direction.zyx; // ( 1, v, u ) pos x

			} else if ( face == 1.0 ) {

				direction = direction.xzy;
				direction.xz *= -1.0; // ( -u, 1, -v ) pos y

			} else if ( face == 2.0 ) {

				direction.x *= -1.0; // ( -u, v, 1 ) pos z

			} else if ( face == 3.0 ) {

				direction = direction.zyx;
				direction.xz *= -1.0; // ( -1, v, -u ) neg x

			} else if ( face == 4.0 ) {

				direction = direction.xzy;
				direction.xy *= -1.0; // ( -u, -1, v ) neg y

			} else if ( face == 5.0 ) {

				direction.z *= -1.0; // ( u, v, -1 ) neg z

			}

			return direction;

		}

		void main() {

			vOutputDirection = getDirection( uv, faceIndex );
			gl_Position = vec4( position, 1.0 );

		}
	`}function Um(i){let e=new WeakMap,t=null;function n(o){if(o&&o.isTexture){let l=o.mapping,d=l===Ma||l===Aa,c=l===Fi||l===Ni;if(d||c)if(o.isRenderTargetTexture&&o.needsPMREMUpdate===!0){o.needsPMREMUpdate=!1;let h=e.get(o);return t===null&&(t=new cr(i)),h=d?t.fromEquirectangular(o,h):t.fromCubemap(o,h),e.set(o,h),h.texture}else{if(e.has(o))return e.get(o).texture;{let h=o.image;if(d&&h&&h.height>0||c&&h&&s(h)){t===null&&(t=new cr(i));let u=d?t.fromEquirectangular(o):t.fromCubemap(o);return e.set(o,u),o.addEventListener("dispose",r),u.texture}else return null}}}return o}function s(o){let l=0,d=6;for(let c=0;c<d;c++)o[c]!==void 0&&l++;return l===d}function r(o){let l=o.target;l.removeEventListener("dispose",r);let d=e.get(l);d!==void 0&&(e.delete(l),d.dispose())}function a(){e=new WeakMap,t!==null&&(t.dispose(),t=null)}return{get:n,dispose:a}}function Om(i){let e={};function t(n){if(e[n]!==void 0)return e[n];let s;switch(n){case"WEBGL_depth_texture":s=i.getExtension("WEBGL_depth_texture")||i.getExtension("MOZ_WEBGL_depth_texture")||i.getExtension("WEBKIT_WEBGL_depth_texture");break;case"EXT_texture_filter_anisotropic":s=i.getExtension("EXT_texture_filter_anisotropic")||i.getExtension("MOZ_EXT_texture_filter_anisotropic")||i.getExtension("WEBKIT_EXT_texture_filter_anisotropic");break;case"WEBGL_compressed_texture_s3tc":s=i.getExtension("WEBGL_compressed_texture_s3tc")||i.getExtension("MOZ_WEBGL_compressed_texture_s3tc")||i.getExtension("WEBKIT_WEBGL_compressed_texture_s3tc");break;case"WEBGL_compressed_texture_pvrtc":s=i.getExtension("WEBGL_compressed_texture_pvrtc")||i.getExtension("WEBKIT_WEBGL_compressed_texture_pvrtc");break;default:s=i.getExtension(n)}return e[n]=s,s}return{has:function(n){return t(n)!==null},init:function(n){n.isWebGL2?(t("EXT_color_buffer_float"),t("WEBGL_clip_cull_distance")):(t("WEBGL_depth_texture"),t("OES_texture_float"),t("OES_texture_half_float"),t("OES_texture_half_float_linear"),t("OES_standard_derivatives"),t("OES_element_index_uint"),t("OES_vertex_array_object"),t("ANGLE_instanced_arrays")),t("OES_texture_float_linear"),t("EXT_color_buffer_half_float"),t("WEBGL_multisampled_render_to_texture")},get:function(n){let s=t(n);return s===null&&console.warn("THREE.WebGLRenderer: "+n+" extension not supported."),s}}}function km(i,e,t,n){let s={},r=new WeakMap;function a(h){let u=h.target;u.index!==null&&e.remove(u.index);for(let x in u.attributes)e.remove(u.attributes[x]);for(let x in u.morphAttributes){let g=u.morphAttributes[x];for(let m=0,f=g.length;m<f;m++)e.remove(g[m])}u.removeEventListener("dispose",a),delete s[u.id];let p=r.get(u);p&&(e.remove(p),r.delete(u)),n.releaseStatesOfGeometry(u),u.isInstancedBufferGeometry===!0&&delete u._maxInstanceCount,t.memory.geometries--}function o(h,u){return s[u.id]===!0||(u.addEventListener("dispose",a),s[u.id]=!0,t.memory.geometries++),u}function l(h){let u=h.attributes;for(let x in u)e.update(u[x],i.ARRAY_BUFFER);let p=h.morphAttributes;for(let x in p){let g=p[x];for(let m=0,f=g.length;m<f;m++)e.update(g[m],i.ARRAY_BUFFER)}}function d(h){let u=[],p=h.index,x=h.attributes.position,g=0;if(p!==null){let _=p.array;g=p.version;for(let y=0,M=_.length;y<M;y+=3){let B=_[y+0],T=_[y+1],A=_[y+2];u.push(B,T,T,A,A,B)}}else if(x!==void 0){let _=x.array;g=x.version;for(let y=0,M=_.length/3-1;y<M;y+=3){let B=y+0,T=y+1,A=y+2;u.push(B,T,T,A,A,B)}}else return;let m=new(Fd(u)?or:rs)(u,1);m.version=g;let f=r.get(h);f&&e.remove(f),r.set(h,m)}function c(h){let u=r.get(h);if(u){let p=h.index;p!==null&&u.version<p.version&&d(h)}else d(h);return r.get(h)}return{get:o,update:l,getWireframeAttribute:c}}function Hm(i,e,t,n){let s=n.isWebGL2,r;function a(p){r=p}let o,l;function d(p){o=p.type,l=p.bytesPerElement}function c(p,x){i.drawElements(r,x,o,p*l),t.update(x,r,1)}function h(p,x,g){if(g===0)return;let m,f;if(s)m=i,f="drawElementsInstanced";else if(m=e.get("ANGLE_instanced_arrays"),f="drawElementsInstancedANGLE",m===null){console.error("THREE.WebGLIndexedBufferRenderer: using THREE.InstancedBufferGeometry but hardware does not support extension ANGLE_instanced_arrays.");return}m[f](r,x,o,p*l,g),t.update(x,r,g)}function u(p,x,g){if(g===0)return;let m=e.get("WEBGL_multi_draw");if(m===null)for(let f=0;f<g;f++)this.render(p[f]/l,x[f]);else{m.multiDrawElementsWEBGL(r,x,0,o,p,0,g);let f=0;for(let _=0;_<g;_++)f+=x[_];t.update(f,r,1)}}this.setMode=a,this.setIndex=d,this.render=c,this.renderInstances=h,this.renderMultiDraw=u}function Gm(i){let e={geometries:0,textures:0},t={frame:0,calls:0,triangles:0,points:0,lines:0};function n(r,a,o){switch(t.calls++,a){case i.TRIANGLES:t.triangles+=o*(r/3);break;case i.LINES:t.lines+=o*(r/2);break;case i.LINE_STRIP:t.lines+=o*(r-1);break;case i.LINE_LOOP:t.lines+=o*r;break;case i.POINTS:t.points+=o*r;break;default:console.error("THREE.WebGLInfo: Unknown draw mode:",a);break}}function s(){t.calls=0,t.triangles=0,t.points=0,t.lines=0}return{memory:e,render:t,programs:null,autoReset:!0,reset:s,update:n}}function zm(i,e){return i[0]-e[0]}function Vm(i,e){return Math.abs(e[1])-Math.abs(i[1])}function Wm(i,e,t){let n={},s=new Float32Array(8),r=new WeakMap,a=new St,o=[];for(let d=0;d<8;d++)o[d]=[d,0];function l(d,c,h){let u=d.morphTargetInfluences;if(e.isWebGL2===!0){let p=c.morphAttributes.position||c.morphAttributes.normal||c.morphAttributes.color,x=p!==void 0?p.length:0,g=r.get(c);if(g===void 0||g.count!==x){let D=function(){W.dispose(),r.delete(c),c.removeEventListener("dispose",D)};g!==void 0&&g.texture.dispose();let _=c.morphAttributes.position!==void 0,y=c.morphAttributes.normal!==void 0,M=c.morphAttributes.color!==void 0,B=c.morphAttributes.position||[],T=c.morphAttributes.normal||[],A=c.morphAttributes.color||[],H=0;_===!0&&(H=1),y===!0&&(H=2),M===!0&&(H=3);let b=c.attributes.position.count*H,v=1;b>e.maxTextureSize&&(v=Math.ceil(b/e.maxTextureSize),b=e.maxTextureSize);let k=new Float32Array(b*v*4*x),W=new ar(k,b,v,x);W.type=Ln,W.needsUpdate=!0;let ie=H*4;for(let P=0;P<x;P++){let V=B[P],Y=T[P],X=A[P],q=b*v*4*P;for(let Z=0;Z<V.count;Z++){let te=Z*ie;_===!0&&(a.fromBufferAttribute(V,Z),k[q+te+0]=a.x,k[q+te+1]=a.y,k[q+te+2]=a.z,k[q+te+3]=0),y===!0&&(a.fromBufferAttribute(Y,Z),k[q+te+4]=a.x,k[q+te+5]=a.y,k[q+te+6]=a.z,k[q+te+7]=0),M===!0&&(a.fromBufferAttribute(X,Z),k[q+te+8]=a.x,k[q+te+9]=a.y,k[q+te+10]=a.z,k[q+te+11]=X.itemSize===4?a.w:1)}}g={count:x,texture:W,size:new we(b,v)},r.set(c,g),c.addEventListener("dispose",D)}let m=0;for(let _=0;_<u.length;_++)m+=u[_];let f=c.morphTargetsRelative?1:1-m;h.getUniforms().setValue(i,"morphTargetBaseInfluence",f),h.getUniforms().setValue(i,"morphTargetInfluences",u),h.getUniforms().setValue(i,"morphTargetsTexture",g.texture,t),h.getUniforms().setValue(i,"morphTargetsTextureSize",g.size)}else{let p=u===void 0?0:u.length,x=n[c.id];if(x===void 0||x.length!==p){x=[];for(let y=0;y<p;y++)x[y]=[y,0];n[c.id]=x}for(let y=0;y<p;y++){let M=x[y];M[0]=y,M[1]=u[y]}x.sort(Vm);for(let y=0;y<8;y++)y<p&&x[y][1]?(o[y][0]=x[y][0],o[y][1]=x[y][1]):(o[y][0]=Number.MAX_SAFE_INTEGER,o[y][1]=0);o.sort(zm);let g=c.morphAttributes.position,m=c.morphAttributes.normal,f=0;for(let y=0;y<8;y++){let M=o[y],B=M[0],T=M[1];B!==Number.MAX_SAFE_INTEGER&&T?(g&&c.getAttribute("morphTarget"+y)!==g[B]&&c.setAttribute("morphTarget"+y,g[B]),m&&c.getAttribute("morphNormal"+y)!==m[B]&&c.setAttribute("morphNormal"+y,m[B]),s[y]=T,f+=T):(g&&c.hasAttribute("morphTarget"+y)===!0&&c.deleteAttribute("morphTarget"+y),m&&c.hasAttribute("morphNormal"+y)===!0&&c.deleteAttribute("morphNormal"+y),s[y]=0)}let _=c.morphTargetsRelative?1:1-f;h.getUniforms().setValue(i,"morphTargetBaseInfluence",_),h.getUniforms().setValue(i,"morphTargetInfluences",s)}}return{update:l}}function qm(i,e,t,n){let s=new WeakMap;function r(l){let d=n.render.frame,c=l.geometry,h=e.get(l,c);if(s.get(h)!==d&&(e.update(h),s.set(h,d)),l.isInstancedMesh&&(l.hasEventListener("dispose",o)===!1&&l.addEventListener("dispose",o),s.get(l)!==d&&(t.update(l.instanceMatrix,i.ARRAY_BUFFER),l.instanceColor!==null&&t.update(l.instanceColor,i.ARRAY_BUFFER),s.set(l,d))),l.isSkinnedMesh){let u=l.skeleton;s.get(u)!==d&&(u.update(),s.set(u,d))}return h}function a(){s=new WeakMap}function o(l){let d=l.target;d.removeEventListener("dispose",o),t.remove(d.instanceMatrix),d.instanceColor!==null&&t.remove(d.instanceColor)}return{update:r,dispose:a}}var ur=class extends It{constructor(e,t,n,s,r,a,o,l,d,c){if(c=c!==void 0?c:Kn,c!==Kn&&c!==Oi)throw new Error("DepthTexture format must be either THREE.DepthFormat or THREE.DepthStencilFormat");n===void 0&&c===Kn&&(n=Dn),n===void 0&&c===Oi&&(n=jn),super(null,s,r,a,o,l,c,n,d),this.isDepthTexture=!0,this.image={width:e,height:t},this.magFilter=o!==void 0?o:lt,this.minFilter=l!==void 0?l:lt,this.flipY=!1,this.generateMipmaps=!1,this.compareFunction=null}copy(e){return super.copy(e),this.compareFunction=e.compareFunction,this}toJSON(e){let t=super.toJSON(e);return this.compareFunction!==null&&(t.compareFunction=this.compareFunction),t}},kd=new It,Hd=new ur(1,1);Hd.compareFunction=Id;var Gd=new ar,zd=new Da,Vd=new dr,Ql=[],ed=[],td=new Float32Array(16),nd=new Float32Array(9),id=new Float32Array(4);function Vi(i,e,t){let n=i[0];if(n<=0||n>0)return i;let s=e*t,r=Ql[s];if(r===void 0&&(r=new Float32Array(s),Ql[s]=r),e!==0){n.toArray(r,0);for(let a=1,o=0;a!==e;++a)o+=t,i[a].toArray(r,o)}return r}function ut(i,e){if(i.length!==e.length)return!1;for(let t=0,n=i.length;t<n;t++)if(i[t]!==e[t])return!1;return!0}function ht(i,e){for(let t=0,n=e.length;t<n;t++)i[t]=e[t]}function Mr(i,e){let t=ed[e];t===void 0&&(t=new Int32Array(e),ed[e]=t);for(let n=0;n!==e;++n)t[n]=i.allocateTextureUnit();return t}function Xm(i,e){let t=this.cache;t[0]!==e&&(i.uniform1f(this.addr,e),t[0]=e)}function Ym(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y)&&(i.uniform2f(this.addr,e.x,e.y),t[0]=e.x,t[1]=e.y);else{if(ut(t,e))return;i.uniform2fv(this.addr,e),ht(t,e)}}function $m(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y||t[2]!==e.z)&&(i.uniform3f(this.addr,e.x,e.y,e.z),t[0]=e.x,t[1]=e.y,t[2]=e.z);else if(e.r!==void 0)(t[0]!==e.r||t[1]!==e.g||t[2]!==e.b)&&(i.uniform3f(this.addr,e.r,e.g,e.b),t[0]=e.r,t[1]=e.g,t[2]=e.b);else{if(ut(t,e))return;i.uniform3fv(this.addr,e),ht(t,e)}}function jm(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y||t[2]!==e.z||t[3]!==e.w)&&(i.uniform4f(this.addr,e.x,e.y,e.z,e.w),t[0]=e.x,t[1]=e.y,t[2]=e.z,t[3]=e.w);else{if(ut(t,e))return;i.uniform4fv(this.addr,e),ht(t,e)}}function Km(i,e){let t=this.cache,n=e.elements;if(n===void 0){if(ut(t,e))return;i.uniformMatrix2fv(this.addr,!1,e),ht(t,e)}else{if(ut(t,n))return;id.set(n),i.uniformMatrix2fv(this.addr,!1,id),ht(t,n)}}function Jm(i,e){let t=this.cache,n=e.elements;if(n===void 0){if(ut(t,e))return;i.uniformMatrix3fv(this.addr,!1,e),ht(t,e)}else{if(ut(t,n))return;nd.set(n),i.uniformMatrix3fv(this.addr,!1,nd),ht(t,n)}}function Zm(i,e){let t=this.cache,n=e.elements;if(n===void 0){if(ut(t,e))return;i.uniformMatrix4fv(this.addr,!1,e),ht(t,e)}else{if(ut(t,n))return;td.set(n),i.uniformMatrix4fv(this.addr,!1,td),ht(t,n)}}function Qm(i,e){let t=this.cache;t[0]!==e&&(i.uniform1i(this.addr,e),t[0]=e)}function ex(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y)&&(i.uniform2i(this.addr,e.x,e.y),t[0]=e.x,t[1]=e.y);else{if(ut(t,e))return;i.uniform2iv(this.addr,e),ht(t,e)}}function tx(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y||t[2]!==e.z)&&(i.uniform3i(this.addr,e.x,e.y,e.z),t[0]=e.x,t[1]=e.y,t[2]=e.z);else{if(ut(t,e))return;i.uniform3iv(this.addr,e),ht(t,e)}}function nx(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y||t[2]!==e.z||t[3]!==e.w)&&(i.uniform4i(this.addr,e.x,e.y,e.z,e.w),t[0]=e.x,t[1]=e.y,t[2]=e.z,t[3]=e.w);else{if(ut(t,e))return;i.uniform4iv(this.addr,e),ht(t,e)}}function ix(i,e){let t=this.cache;t[0]!==e&&(i.uniform1ui(this.addr,e),t[0]=e)}function sx(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y)&&(i.uniform2ui(this.addr,e.x,e.y),t[0]=e.x,t[1]=e.y);else{if(ut(t,e))return;i.uniform2uiv(this.addr,e),ht(t,e)}}function rx(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y||t[2]!==e.z)&&(i.uniform3ui(this.addr,e.x,e.y,e.z),t[0]=e.x,t[1]=e.y,t[2]=e.z);else{if(ut(t,e))return;i.uniform3uiv(this.addr,e),ht(t,e)}}function ax(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y||t[2]!==e.z||t[3]!==e.w)&&(i.uniform4ui(this.addr,e.x,e.y,e.z,e.w),t[0]=e.x,t[1]=e.y,t[2]=e.z,t[3]=e.w);else{if(ut(t,e))return;i.uniform4uiv(this.addr,e),ht(t,e)}}function ox(i,e,t){let n=this.cache,s=t.allocateTextureUnit();n[0]!==s&&(i.uniform1i(this.addr,s),n[0]=s);let r=this.type===i.SAMPLER_2D_SHADOW?Hd:kd;t.setTexture2D(e||r,s)}function lx(i,e,t){let n=this.cache,s=t.allocateTextureUnit();n[0]!==s&&(i.uniform1i(this.addr,s),n[0]=s),t.setTexture3D(e||zd,s)}function dx(i,e,t){let n=this.cache,s=t.allocateTextureUnit();n[0]!==s&&(i.uniform1i(this.addr,s),n[0]=s),t.setTextureCube(e||Vd,s)}function cx(i,e,t){let n=this.cache,s=t.allocateTextureUnit();n[0]!==s&&(i.uniform1i(this.addr,s),n[0]=s),t.setTexture2DArray(e||Gd,s)}function ux(i){switch(i){case 5126:return Xm;case 35664:return Ym;case 35665:return $m;case 35666:return jm;case 35674:return Km;case 35675:return Jm;case 35676:return Zm;case 5124:case 35670:return Qm;case 35667:case 35671:return ex;case 35668:case 35672:return tx;case 35669:case 35673:return nx;case 5125:return ix;case 36294:return sx;case 36295:return rx;case 36296:return ax;case 35678:case 36198:case 36298:case 36306:case 35682:return ox;case 35679:case 36299:case 36307:return lx;case 35680:case 36300:case 36308:case 36293:return dx;case 36289:case 36303:case 36311:case 36292:return cx}}function hx(i,e){i.uniform1fv(this.addr,e)}function px(i,e){let t=Vi(e,this.size,2);i.uniform2fv(this.addr,t)}function fx(i,e){let t=Vi(e,this.size,3);i.uniform3fv(this.addr,t)}function mx(i,e){let t=Vi(e,this.size,4);i.uniform4fv(this.addr,t)}function xx(i,e){let t=Vi(e,this.size,4);i.uniformMatrix2fv(this.addr,!1,t)}function gx(i,e){let t=Vi(e,this.size,9);i.uniformMatrix3fv(this.addr,!1,t)}function yx(i,e){let t=Vi(e,this.size,16);i.uniformMatrix4fv(this.addr,!1,t)}function Sx(i,e){i.uniform1iv(this.addr,e)}function bx(i,e){i.uniform2iv(this.addr,e)}function Cx(i,e){i.uniform3iv(this.addr,e)}function Ex(i,e){i.uniform4iv(this.addr,e)}function vx(i,e){i.uniform1uiv(this.addr,e)}function _x(i,e){i.uniform2uiv(this.addr,e)}function Mx(i,e){i.uniform3uiv(this.addr,e)}function Ax(i,e){i.uniform4uiv(this.addr,e)}function wx(i,e,t){let n=this.cache,s=e.length,r=Mr(t,s);ut(n,r)||(i.uniform1iv(this.addr,r),ht(n,r));for(let a=0;a!==s;++a)t.setTexture2D(e[a]||kd,r[a])}function Tx(i,e,t){let n=this.cache,s=e.length,r=Mr(t,s);ut(n,r)||(i.uniform1iv(this.addr,r),ht(n,r));for(let a=0;a!==s;++a)t.setTexture3D(e[a]||zd,r[a])}function Rx(i,e,t){let n=this.cache,s=e.length,r=Mr(t,s);ut(n,r)||(i.uniform1iv(this.addr,r),ht(n,r));for(let a=0;a!==s;++a)t.setTextureCube(e[a]||Vd,r[a])}function Bx(i,e,t){let n=this.cache,s=e.length,r=Mr(t,s);ut(n,r)||(i.uniform1iv(this.addr,r),ht(n,r));for(let a=0;a!==s;++a)t.setTexture2DArray(e[a]||Gd,r[a])}function Dx(i){switch(i){case 5126:return hx;case 35664:return px;case 35665:return fx;case 35666:return mx;case 35674:return xx;case 35675:return gx;case 35676:return yx;case 5124:case 35670:return Sx;case 35667:case 35671:return bx;case 35668:case 35672:return Cx;case 35669:case 35673:return Ex;case 5125:return vx;case 36294:return _x;case 36295:return Mx;case 36296:return Ax;case 35678:case 36198:case 36298:case 36306:case 35682:return wx;case 35679:case 36299:case 36307:return Tx;case 35680:case 36300:case 36308:case 36293:return Rx;case 36289:case 36303:case 36311:case 36292:return Bx}}var Pa=class{constructor(e,t,n){this.id=e,this.addr=n,this.cache=[],this.type=t.type,this.setValue=ux(t.type)}},Fa=class{constructor(e,t,n){this.id=e,this.addr=n,this.cache=[],this.type=t.type,this.size=t.size,this.setValue=Dx(t.type)}},Na=class{constructor(e){this.id=e,this.seq=[],this.map={}}setValue(e,t,n){let s=this.seq;for(let r=0,a=s.length;r!==a;++r){let o=s[r];o.setValue(e,t[o.id],n)}}},ba=/(\w+)(\])?(\[|\.)?/g;function sd(i,e){i.seq.push(e),i.map[e.id]=e}function Lx(i,e,t){let n=i.name,s=n.length;for(ba.lastIndex=0;;){let r=ba.exec(n),a=ba.lastIndex,o=r[1],l=r[2]==="]",d=r[3];if(l&&(o=o|0),d===void 0||d==="["&&a+2===s){sd(t,d===void 0?new Pa(o,i,e):new Fa(o,i,e));break}else{let h=t.map[o];h===void 0&&(h=new Na(o),sd(t,h)),t=h}}}var Pi=class{constructor(e,t){this.seq=[],this.map={};let n=e.getProgramParameter(t,e.ACTIVE_UNIFORMS);for(let s=0;s<n;++s){let r=e.getActiveUniform(t,s),a=e.getUniformLocation(t,r.name);Lx(r,a,this)}}setValue(e,t,n,s){let r=this.map[t];r!==void 0&&r.setValue(e,n,s)}setOptional(e,t,n){let s=t[n];s!==void 0&&this.setValue(e,n,s)}static upload(e,t,n,s){for(let r=0,a=t.length;r!==a;++r){let o=t[r],l=n[o.id];l.needsUpdate!==!1&&o.setValue(e,l.value,s)}}static seqWithValue(e,t){let n=[];for(let s=0,r=e.length;s!==r;++s){let a=e[s];a.id in t&&n.push(a)}return n}};function rd(i,e,t){let n=i.createShader(e);return i.shaderSource(n,t),i.compileShader(n),n}var Ix=37297,Px=0;function Fx(i,e){let t=i.split(`
`),n=[],s=Math.max(e-6,0),r=Math.min(e+6,t.length);for(let a=s;a<r;a++){let o=a+1;n.push(`${o===e?">":" "} ${o}: ${t[a]}`)}return n.join(`
`)}function Nx(i){let e=je.getPrimaries(je.workingColorSpace),t=je.getPrimaries(i),n;switch(e===t?n="":e===er&&t===Qs?n="LinearDisplayP3ToLinearSRGB":e===Qs&&t===er&&(n="LinearSRGBToLinearDisplayP3"),i){case sn:case _r:return[n,"LinearTransferOETF"];case bt:case co:return[n,"sRGBTransferOETF"];default:return console.warn("THREE.WebGLProgram: Unsupported color space:",i),[n,"LinearTransferOETF"]}}function ad(i,e,t){let n=i.getShaderParameter(e,i.COMPILE_STATUS),s=i.getShaderInfoLog(e).trim();if(n&&s==="")return"";let r=/ERROR: 0:(\d+)/.exec(s);if(r){let a=parseInt(r[1]);return t.toUpperCase()+`

`+s+`

`+Fx(i.getShaderSource(e),a)}else return s}function Ux(i,e){let t=Nx(e);return`vec4 ${i}( vec4 value ) { return ${t[0]}( ${t[1]}( value ) ); }`}function Ox(i,e){let t;switch(e){case Vu:t="Linear";break;case Wu:t="Reinhard";break;case qu:t="OptimizedCineon";break;case Xu:t="ACESFilmic";break;case $u:t="AgX";break;case Yu:t="Custom";break;default:console.warn("THREE.WebGLProgram: Unsupported toneMapping:",e),t="Linear"}return"vec3 "+i+"( vec3 color ) { return "+t+"ToneMapping( color ); }"}function kx(i){return[i.extensionDerivatives||i.envMapCubeUVHeight||i.bumpMap||i.normalMapTangentSpace||i.clearcoatNormalMap||i.flatShading||i.shaderID==="physical"?"#extension GL_OES_standard_derivatives : enable":"",(i.extensionFragDepth||i.logarithmicDepthBuffer)&&i.rendererExtensionFragDepth?"#extension GL_EXT_frag_depth : enable":"",i.extensionDrawBuffers&&i.rendererExtensionDrawBuffers?"#extension GL_EXT_draw_buffers : require":"",(i.extensionShaderTextureLOD||i.envMap||i.transmission)&&i.rendererExtensionShaderTextureLod?"#extension GL_EXT_shader_texture_lod : enable":""].filter(Di).join(`
`)}function Hx(i){return[i.extensionClipCullDistance?"#extension GL_ANGLE_clip_cull_distance : require":""].filter(Di).join(`
`)}function Gx(i){let e=[];for(let t in i){let n=i[t];n!==!1&&e.push("#define "+t+" "+n)}return e.join(`
`)}function zx(i,e){let t={},n=i.getProgramParameter(e,i.ACTIVE_ATTRIBUTES);for(let s=0;s<n;s++){let r=i.getActiveAttrib(e,s),a=r.name,o=1;r.type===i.FLOAT_MAT2&&(o=2),r.type===i.FLOAT_MAT3&&(o=3),r.type===i.FLOAT_MAT4&&(o=4),t[a]={type:r.type,location:i.getAttribLocation(e,a),locationSize:o}}return t}function Di(i){return i!==""}function od(i,e){let t=e.numSpotLightShadows+e.numSpotLightMaps-e.numSpotLightShadowsWithMaps;return i.replace(/NUM_DIR_LIGHTS/g,e.numDirLights).replace(/NUM_SPOT_LIGHTS/g,e.numSpotLights).replace(/NUM_SPOT_LIGHT_MAPS/g,e.numSpotLightMaps).replace(/NUM_SPOT_LIGHT_COORDS/g,t).replace(/NUM_RECT_AREA_LIGHTS/g,e.numRectAreaLights).replace(/NUM_POINT_LIGHTS/g,e.numPointLights).replace(/NUM_HEMI_LIGHTS/g,e.numHemiLights).replace(/NUM_DIR_LIGHT_SHADOWS/g,e.numDirLightShadows).replace(/NUM_SPOT_LIGHT_SHADOWS_WITH_MAPS/g,e.numSpotLightShadowsWithMaps).replace(/NUM_SPOT_LIGHT_SHADOWS/g,e.numSpotLightShadows).replace(/NUM_POINT_LIGHT_SHADOWS/g,e.numPointLightShadows)}function ld(i,e){return i.replace(/NUM_CLIPPING_PLANES/g,e.numClippingPlanes).replace(/UNION_CLIPPING_PLANES/g,e.numClippingPlanes-e.numClipIntersection)}var Vx=/^[ \t]*#include +<([\w\d./]+)>/gm;function Ua(i){return i.replace(Vx,qx)}var Wx=new Map([["encodings_fragment","colorspace_fragment"],["encodings_pars_fragment","colorspace_pars_fragment"],["output_fragment","opaque_fragment"]]);function qx(i,e){let t=Ue[e];if(t===void 0){let n=Wx.get(e);if(n!==void 0)t=Ue[n],console.warn('THREE.WebGLRenderer: Shader chunk "%s" has been deprecated. Use "%s" instead.',e,n);else throw new Error("Can not resolve #include <"+e+">")}return Ua(t)}var Xx=/#pragma unroll_loop_start\s+for\s*\(\s*int\s+i\s*=\s*(\d+)\s*;\s*i\s*<\s*(\d+)\s*;\s*i\s*\+\+\s*\)\s*{([\s\S]+?)}\s+#pragma unroll_loop_end/g;function dd(i){return i.replace(Xx,Yx)}function Yx(i,e,t,n){let s="";for(let r=parseInt(e);r<parseInt(t);r++)s+=n.replace(/\[\s*i\s*\]/g,"[ "+r+" ]").replace(/UNROLLED_LOOP_INDEX/g,r);return s}function cd(i){let e="precision "+i.precision+` float;
precision `+i.precision+" int;";return i.precision==="highp"?e+=`
#define HIGH_PRECISION`:i.precision==="mediump"?e+=`
#define MEDIUM_PRECISION`:i.precision==="lowp"&&(e+=`
#define LOW_PRECISION`),e}function $x(i){let e="SHADOWMAP_TYPE_BASIC";return i.shadowMapType===Ed?e="SHADOWMAP_TYPE_PCF":i.shadowMapType===gu?e="SHADOWMAP_TYPE_PCF_SOFT":i.shadowMapType===Cn&&(e="SHADOWMAP_TYPE_VSM"),e}function jx(i){let e="ENVMAP_TYPE_CUBE";if(i.envMap)switch(i.envMapMode){case Fi:case Ni:e="ENVMAP_TYPE_CUBE";break;case vr:e="ENVMAP_TYPE_CUBE_UV";break}return e}function Kx(i){let e="ENVMAP_MODE_REFLECTION";if(i.envMap)switch(i.envMapMode){case Ni:e="ENVMAP_MODE_REFRACTION";break}return e}function Jx(i){let e="ENVMAP_BLENDING_NONE";if(i.envMap)switch(i.combine){case ao:e="ENVMAP_BLENDING_MULTIPLY";break;case Gu:e="ENVMAP_BLENDING_MIX";break;case zu:e="ENVMAP_BLENDING_ADD";break}return e}function Zx(i){let e=i.envMapCubeUVHeight;if(e===null)return null;let t=Math.log2(e)-2,n=1/e;return{texelWidth:1/(3*Math.max(Math.pow(2,t),7*16)),texelHeight:n,maxMip:t}}function Qx(i,e,t,n){let s=i.getContext(),r=t.defines,a=t.vertexShader,o=t.fragmentShader,l=$x(t),d=jx(t),c=Kx(t),h=Jx(t),u=Zx(t),p=t.isWebGL2?"":kx(t),x=Hx(t),g=Gx(r),m=s.createProgram(),f,_,y=t.glslVersion?"#version "+t.glslVersion+`
`:"";t.isRawShaderMaterial?(f=["#define SHADER_TYPE "+t.shaderType,"#define SHADER_NAME "+t.shaderName,g].filter(Di).join(`
`),f.length>0&&(f+=`
`),_=[p,"#define SHADER_TYPE "+t.shaderType,"#define SHADER_NAME "+t.shaderName,g].filter(Di).join(`
`),_.length>0&&(_+=`
`)):(f=[cd(t),"#define SHADER_TYPE "+t.shaderType,"#define SHADER_NAME "+t.shaderName,g,t.extensionClipCullDistance?"#define USE_CLIP_DISTANCE":"",t.batching?"#define USE_BATCHING":"",t.instancing?"#define USE_INSTANCING":"",t.instancingColor?"#define USE_INSTANCING_COLOR":"",t.useFog&&t.fog?"#define USE_FOG":"",t.useFog&&t.fogExp2?"#define FOG_EXP2":"",t.map?"#define USE_MAP":"",t.envMap?"#define USE_ENVMAP":"",t.envMap?"#define "+c:"",t.lightMap?"#define USE_LIGHTMAP":"",t.aoMap?"#define USE_AOMAP":"",t.bumpMap?"#define USE_BUMPMAP":"",t.normalMap?"#define USE_NORMALMAP":"",t.normalMapObjectSpace?"#define USE_NORMALMAP_OBJECTSPACE":"",t.normalMapTangentSpace?"#define USE_NORMALMAP_TANGENTSPACE":"",t.displacementMap?"#define USE_DISPLACEMENTMAP":"",t.emissiveMap?"#define USE_EMISSIVEMAP":"",t.anisotropy?"#define USE_ANISOTROPY":"",t.anisotropyMap?"#define USE_ANISOTROPYMAP":"",t.clearcoatMap?"#define USE_CLEARCOATMAP":"",t.clearcoatRoughnessMap?"#define USE_CLEARCOAT_ROUGHNESSMAP":"",t.clearcoatNormalMap?"#define USE_CLEARCOAT_NORMALMAP":"",t.iridescenceMap?"#define USE_IRIDESCENCEMAP":"",t.iridescenceThicknessMap?"#define USE_IRIDESCENCE_THICKNESSMAP":"",t.specularMap?"#define USE_SPECULARMAP":"",t.specularColorMap?"#define USE_SPECULAR_COLORMAP":"",t.specularIntensityMap?"#define USE_SPECULAR_INTENSITYMAP":"",t.roughnessMap?"#define USE_ROUGHNESSMAP":"",t.metalnessMap?"#define USE_METALNESSMAP":"",t.alphaMap?"#define USE_ALPHAMAP":"",t.alphaHash?"#define USE_ALPHAHASH":"",t.transmission?"#define USE_TRANSMISSION":"",t.transmissionMap?"#define USE_TRANSMISSIONMAP":"",t.thicknessMap?"#define USE_THICKNESSMAP":"",t.sheenColorMap?"#define USE_SHEEN_COLORMAP":"",t.sheenRoughnessMap?"#define USE_SHEEN_ROUGHNESSMAP":"",t.mapUv?"#define MAP_UV "+t.mapUv:"",t.alphaMapUv?"#define ALPHAMAP_UV "+t.alphaMapUv:"",t.lightMapUv?"#define LIGHTMAP_UV "+t.lightMapUv:"",t.aoMapUv?"#define AOMAP_UV "+t.aoMapUv:"",t.emissiveMapUv?"#define EMISSIVEMAP_UV "+t.emissiveMapUv:"",t.bumpMapUv?"#define BUMPMAP_UV "+t.bumpMapUv:"",t.normalMapUv?"#define NORMALMAP_UV "+t.normalMapUv:"",t.displacementMapUv?"#define DISPLACEMENTMAP_UV "+t.displacementMapUv:"",t.metalnessMapUv?"#define METALNESSMAP_UV "+t.metalnessMapUv:"",t.roughnessMapUv?"#define ROUGHNESSMAP_UV "+t.roughnessMapUv:"",t.anisotropyMapUv?"#define ANISOTROPYMAP_UV "+t.anisotropyMapUv:"",t.clearcoatMapUv?"#define CLEARCOATMAP_UV "+t.clearcoatMapUv:"",t.clearcoatNormalMapUv?"#define CLEARCOAT_NORMALMAP_UV "+t.clearcoatNormalMapUv:"",t.clearcoatRoughnessMapUv?"#define CLEARCOAT_ROUGHNESSMAP_UV "+t.clearcoatRoughnessMapUv:"",t.iridescenceMapUv?"#define IRIDESCENCEMAP_UV "+t.iridescenceMapUv:"",t.iridescenceThicknessMapUv?"#define IRIDESCENCE_THICKNESSMAP_UV "+t.iridescenceThicknessMapUv:"",t.sheenColorMapUv?"#define SHEEN_COLORMAP_UV "+t.sheenColorMapUv:"",t.sheenRoughnessMapUv?"#define SHEEN_ROUGHNESSMAP_UV "+t.sheenRoughnessMapUv:"",t.specularMapUv?"#define SPECULARMAP_UV "+t.specularMapUv:"",t.specularColorMapUv?"#define SPECULAR_COLORMAP_UV "+t.specularColorMapUv:"",t.specularIntensityMapUv?"#define SPECULAR_INTENSITYMAP_UV "+t.specularIntensityMapUv:"",t.transmissionMapUv?"#define TRANSMISSIONMAP_UV "+t.transmissionMapUv:"",t.thicknessMapUv?"#define THICKNESSMAP_UV "+t.thicknessMapUv:"",t.vertexTangents&&t.flatShading===!1?"#define USE_TANGENT":"",t.vertexColors?"#define USE_COLOR":"",t.vertexAlphas?"#define USE_COLOR_ALPHA":"",t.vertexUv1s?"#define USE_UV1":"",t.vertexUv2s?"#define USE_UV2":"",t.vertexUv3s?"#define USE_UV3":"",t.pointsUvs?"#define USE_POINTS_UV":"",t.flatShading?"#define FLAT_SHADED":"",t.skinning?"#define USE_SKINNING":"",t.morphTargets?"#define USE_MORPHTARGETS":"",t.morphNormals&&t.flatShading===!1?"#define USE_MORPHNORMALS":"",t.morphColors&&t.isWebGL2?"#define USE_MORPHCOLORS":"",t.morphTargetsCount>0&&t.isWebGL2?"#define MORPHTARGETS_TEXTURE":"",t.morphTargetsCount>0&&t.isWebGL2?"#define MORPHTARGETS_TEXTURE_STRIDE "+t.morphTextureStride:"",t.morphTargetsCount>0&&t.isWebGL2?"#define MORPHTARGETS_COUNT "+t.morphTargetsCount:"",t.doubleSided?"#define DOUBLE_SIDED":"",t.flipSided?"#define FLIP_SIDED":"",t.shadowMapEnabled?"#define USE_SHADOWMAP":"",t.shadowMapEnabled?"#define "+l:"",t.sizeAttenuation?"#define USE_SIZEATTENUATION":"",t.numLightProbes>0?"#define USE_LIGHT_PROBES":"",t.useLegacyLights?"#define LEGACY_LIGHTS":"",t.logarithmicDepthBuffer?"#define USE_LOGDEPTHBUF":"",t.logarithmicDepthBuffer&&t.rendererExtensionFragDepth?"#define USE_LOGDEPTHBUF_EXT":"","uniform mat4 modelMatrix;","uniform mat4 modelViewMatrix;","uniform mat4 projectionMatrix;","uniform mat4 viewMatrix;","uniform mat3 normalMatrix;","uniform vec3 cameraPosition;","uniform bool isOrthographic;","#ifdef USE_INSTANCING","	attribute mat4 instanceMatrix;","#endif","#ifdef USE_INSTANCING_COLOR","	attribute vec3 instanceColor;","#endif","attribute vec3 position;","attribute vec3 normal;","attribute vec2 uv;","#ifdef USE_UV1","	attribute vec2 uv1;","#endif","#ifdef USE_UV2","	attribute vec2 uv2;","#endif","#ifdef USE_UV3","	attribute vec2 uv3;","#endif","#ifdef USE_TANGENT","	attribute vec4 tangent;","#endif","#if defined( USE_COLOR_ALPHA )","	attribute vec4 color;","#elif defined( USE_COLOR )","	attribute vec3 color;","#endif","#if ( defined( USE_MORPHTARGETS ) && ! defined( MORPHTARGETS_TEXTURE ) )","	attribute vec3 morphTarget0;","	attribute vec3 morphTarget1;","	attribute vec3 morphTarget2;","	attribute vec3 morphTarget3;","	#ifdef USE_MORPHNORMALS","		attribute vec3 morphNormal0;","		attribute vec3 morphNormal1;","		attribute vec3 morphNormal2;","		attribute vec3 morphNormal3;","	#else","		attribute vec3 morphTarget4;","		attribute vec3 morphTarget5;","		attribute vec3 morphTarget6;","		attribute vec3 morphTarget7;","	#endif","#endif","#ifdef USE_SKINNING","	attribute vec4 skinIndex;","	attribute vec4 skinWeight;","#endif",`
`].filter(Di).join(`
`),_=[p,cd(t),"#define SHADER_TYPE "+t.shaderType,"#define SHADER_NAME "+t.shaderName,g,t.useFog&&t.fog?"#define USE_FOG":"",t.useFog&&t.fogExp2?"#define FOG_EXP2":"",t.map?"#define USE_MAP":"",t.matcap?"#define USE_MATCAP":"",t.envMap?"#define USE_ENVMAP":"",t.envMap?"#define "+d:"",t.envMap?"#define "+c:"",t.envMap?"#define "+h:"",u?"#define CUBEUV_TEXEL_WIDTH "+u.texelWidth:"",u?"#define CUBEUV_TEXEL_HEIGHT "+u.texelHeight:"",u?"#define CUBEUV_MAX_MIP "+u.maxMip+".0":"",t.lightMap?"#define USE_LIGHTMAP":"",t.aoMap?"#define USE_AOMAP":"",t.bumpMap?"#define USE_BUMPMAP":"",t.normalMap?"#define USE_NORMALMAP":"",t.normalMapObjectSpace?"#define USE_NORMALMAP_OBJECTSPACE":"",t.normalMapTangentSpace?"#define USE_NORMALMAP_TANGENTSPACE":"",t.emissiveMap?"#define USE_EMISSIVEMAP":"",t.anisotropy?"#define USE_ANISOTROPY":"",t.anisotropyMap?"#define USE_ANISOTROPYMAP":"",t.clearcoat?"#define USE_CLEARCOAT":"",t.clearcoatMap?"#define USE_CLEARCOATMAP":"",t.clearcoatRoughnessMap?"#define USE_CLEARCOAT_ROUGHNESSMAP":"",t.clearcoatNormalMap?"#define USE_CLEARCOAT_NORMALMAP":"",t.iridescence?"#define USE_IRIDESCENCE":"",t.iridescenceMap?"#define USE_IRIDESCENCEMAP":"",t.iridescenceThicknessMap?"#define USE_IRIDESCENCE_THICKNESSMAP":"",t.specularMap?"#define USE_SPECULARMAP":"",t.specularColorMap?"#define USE_SPECULAR_COLORMAP":"",t.specularIntensityMap?"#define USE_SPECULAR_INTENSITYMAP":"",t.roughnessMap?"#define USE_ROUGHNESSMAP":"",t.metalnessMap?"#define USE_METALNESSMAP":"",t.alphaMap?"#define USE_ALPHAMAP":"",t.alphaTest?"#define USE_ALPHATEST":"",t.alphaHash?"#define USE_ALPHAHASH":"",t.sheen?"#define USE_SHEEN":"",t.sheenColorMap?"#define USE_SHEEN_COLORMAP":"",t.sheenRoughnessMap?"#define USE_SHEEN_ROUGHNESSMAP":"",t.transmission?"#define USE_TRANSMISSION":"",t.transmissionMap?"#define USE_TRANSMISSIONMAP":"",t.thicknessMap?"#define USE_THICKNESSMAP":"",t.vertexTangents&&t.flatShading===!1?"#define USE_TANGENT":"",t.vertexColors||t.instancingColor?"#define USE_COLOR":"",t.vertexAlphas?"#define USE_COLOR_ALPHA":"",t.vertexUv1s?"#define USE_UV1":"",t.vertexUv2s?"#define USE_UV2":"",t.vertexUv3s?"#define USE_UV3":"",t.pointsUvs?"#define USE_POINTS_UV":"",t.gradientMap?"#define USE_GRADIENTMAP":"",t.flatShading?"#define FLAT_SHADED":"",t.doubleSided?"#define DOUBLE_SIDED":"",t.flipSided?"#define FLIP_SIDED":"",t.shadowMapEnabled?"#define USE_SHADOWMAP":"",t.shadowMapEnabled?"#define "+l:"",t.premultipliedAlpha?"#define PREMULTIPLIED_ALPHA":"",t.numLightProbes>0?"#define USE_LIGHT_PROBES":"",t.useLegacyLights?"#define LEGACY_LIGHTS":"",t.decodeVideoTexture?"#define DECODE_VIDEO_TEXTURE":"",t.logarithmicDepthBuffer?"#define USE_LOGDEPTHBUF":"",t.logarithmicDepthBuffer&&t.rendererExtensionFragDepth?"#define USE_LOGDEPTHBUF_EXT":"","uniform mat4 viewMatrix;","uniform vec3 cameraPosition;","uniform bool isOrthographic;",t.toneMapping!==Pn?"#define TONE_MAPPING":"",t.toneMapping!==Pn?Ue.tonemapping_pars_fragment:"",t.toneMapping!==Pn?Ox("toneMapping",t.toneMapping):"",t.dithering?"#define DITHERING":"",t.opaque?"#define OPAQUE":"",Ue.colorspace_pars_fragment,Ux("linearToOutputTexel",t.outputColorSpace),t.useDepthPacking?"#define DEPTH_PACKING "+t.depthPacking:"",`
`].filter(Di).join(`
`)),a=Ua(a),a=od(a,t),a=ld(a,t),o=Ua(o),o=od(o,t),o=ld(o,t),a=dd(a),o=dd(o),t.isWebGL2&&t.isRawShaderMaterial!==!0&&(y=`#version 300 es
`,f=[x,"precision mediump sampler2DArray;","#define attribute in","#define varying out","#define texture2D texture"].join(`
`)+`
`+f,_=["precision mediump sampler2DArray;","#define varying in",t.glslVersion===Rl?"":"layout(location = 0) out highp vec4 pc_fragColor;",t.glslVersion===Rl?"":"#define gl_FragColor pc_fragColor","#define gl_FragDepthEXT gl_FragDepth","#define texture2D texture","#define textureCube texture","#define texture2DProj textureProj","#define texture2DLodEXT textureLod","#define texture2DProjLodEXT textureProjLod","#define textureCubeLodEXT textureLod","#define texture2DGradEXT textureGrad","#define texture2DProjGradEXT textureProjGrad","#define textureCubeGradEXT textureGrad"].join(`
`)+`
`+_);let M=y+f+a,B=y+_+o,T=rd(s,s.VERTEX_SHADER,M),A=rd(s,s.FRAGMENT_SHADER,B);s.attachShader(m,T),s.attachShader(m,A),t.index0AttributeName!==void 0?s.bindAttribLocation(m,0,t.index0AttributeName):t.morphTargets===!0&&s.bindAttribLocation(m,0,"position"),s.linkProgram(m);function H(W){if(i.debug.checkShaderErrors){let ie=s.getProgramInfoLog(m).trim(),D=s.getShaderInfoLog(T).trim(),P=s.getShaderInfoLog(A).trim(),V=!0,Y=!0;if(s.getProgramParameter(m,s.LINK_STATUS)===!1)if(V=!1,typeof i.debug.onShaderError=="function")i.debug.onShaderError(s,m,T,A);else{let X=ad(s,T,"vertex"),q=ad(s,A,"fragment");console.error("THREE.WebGLProgram: Shader Error "+s.getError()+" - VALIDATE_STATUS "+s.getProgramParameter(m,s.VALIDATE_STATUS)+`

Program Info Log: `+ie+`
`+X+`
`+q)}else ie!==""?console.warn("THREE.WebGLProgram: Program Info Log:",ie):(D===""||P==="")&&(Y=!1);Y&&(W.diagnostics={runnable:V,programLog:ie,vertexShader:{log:D,prefix:f},fragmentShader:{log:P,prefix:_}})}s.deleteShader(T),s.deleteShader(A),b=new Pi(s,m),v=zx(s,m)}let b;this.getUniforms=function(){return b===void 0&&H(this),b};let v;this.getAttributes=function(){return v===void 0&&H(this),v};let k=t.rendererExtensionParallelShaderCompile===!1;return this.isReady=function(){return k===!1&&(k=s.getProgramParameter(m,Ix)),k},this.destroy=function(){n.releaseStatesOfProgram(this),s.deleteProgram(m),this.program=void 0},this.type=t.shaderType,this.name=t.shaderName,this.id=Px++,this.cacheKey=e,this.usedTimes=1,this.program=m,this.vertexShader=T,this.fragmentShader=A,this}var e0=0,Oa=class{constructor(){this.shaderCache=new Map,this.materialCache=new Map}update(e){let t=e.vertexShader,n=e.fragmentShader,s=this._getShaderStage(t),r=this._getShaderStage(n),a=this._getShaderCacheForMaterial(e);return a.has(s)===!1&&(a.add(s),s.usedTimes++),a.has(r)===!1&&(a.add(r),r.usedTimes++),this}remove(e){let t=this.materialCache.get(e);for(let n of t)n.usedTimes--,n.usedTimes===0&&this.shaderCache.delete(n.code);return this.materialCache.delete(e),this}getVertexShaderID(e){return this._getShaderStage(e.vertexShader).id}getFragmentShaderID(e){return this._getShaderStage(e.fragmentShader).id}dispose(){this.shaderCache.clear(),this.materialCache.clear()}_getShaderCacheForMaterial(e){let t=this.materialCache,n=t.get(e);return n===void 0&&(n=new Set,t.set(e,n)),n}_getShaderStage(e){let t=this.shaderCache,n=t.get(e);return n===void 0&&(n=new ka(e),t.set(e,n)),n}},ka=class{constructor(e){this.id=e0++,this.code=e,this.usedTimes=0}};function t0(i,e,t,n,s,r,a){let o=new ss,l=new Oa,d=[],c=s.isWebGL2,h=s.logarithmicDepthBuffer,u=s.vertexTextures,p=s.precision,x={MeshDepthMaterial:"depth",MeshDistanceMaterial:"distanceRGBA",MeshNormalMaterial:"normal",MeshBasicMaterial:"basic",MeshLambertMaterial:"lambert",MeshPhongMaterial:"phong",MeshToonMaterial:"toon",MeshStandardMaterial:"physical",MeshPhysicalMaterial:"physical",MeshMatcapMaterial:"matcap",LineBasicMaterial:"basic",LineDashedMaterial:"dashed",PointsMaterial:"points",ShadowMaterial:"shadow",SpriteMaterial:"sprite"};function g(b){return b===0?"uv":`uv${b}`}function m(b,v,k,W,ie){let D=W.fog,P=ie.geometry,V=b.isMeshStandardMaterial?W.environment:null,Y=(b.isMeshStandardMaterial?t:e).get(b.envMap||V),X=Y&&Y.mapping===vr?Y.image.height:null,q=x[b.type];b.precision!==null&&(p=s.getMaxPrecision(b.precision),p!==b.precision&&console.warn("THREE.WebGLProgram.getParameters:",b.precision,"not supported, using",p,"instead."));let Z=P.morphAttributes.position||P.morphAttributes.normal||P.morphAttributes.color,te=Z!==void 0?Z.length:0,he=0;P.morphAttributes.position!==void 0&&(he=1),P.morphAttributes.normal!==void 0&&(he=2),P.morphAttributes.color!==void 0&&(he=3);let z,j,ue,Se;if(q){let Tt=cn[q];z=Tt.vertexShader,j=Tt.fragmentShader}else z=b.vertexShader,j=b.fragmentShader,l.update(b),ue=l.getVertexShaderID(b),Se=l.getFragmentShaderID(b);let ge=i.getRenderTarget(),De=ie.isInstancedMesh===!0,Le=ie.isBatchedMesh===!0,_e=!!b.map,We=!!b.matcap,F=!!Y,pt=!!b.aoMap,Ee=!!b.lightMap,Te=!!b.bumpMap,me=!!b.normalMap,Qe=!!b.displacementMap,Ie=!!b.emissiveMap,E=!!b.metalnessMap,S=!!b.roughnessMap,N=b.anisotropy>0,ee=b.clearcoat>0,J=b.iridescence>0,Q=b.sheen>0,xe=b.transmission>0,ce=N&&!!b.anisotropyMap,fe=ee&&!!b.clearcoatMap,Me=ee&&!!b.clearcoatNormalMap,Fe=ee&&!!b.clearcoatRoughnessMap,K=J&&!!b.iridescenceMap,qe=J&&!!b.iridescenceThicknessMap,w=Q&&!!b.sheenColorMap,$=Q&&!!b.sheenRoughnessMap,oe=!!b.specularMap,ne=!!b.specularColorMap,ye=!!b.specularIntensityMap,ze=xe&&!!b.transmissionMap,Xe=xe&&!!b.thicknessMap,ke=!!b.gradientMap,ae=!!b.alphaMap,R=b.alphaTest>0,se=!!b.alphaHash,re=!!b.extensions,ve=!!P.attributes.uv1,be=!!P.attributes.uv2,Ye=!!P.attributes.uv3,$e=Pn;return b.toneMapped&&(ge===null||ge.isXRRenderTarget===!0)&&($e=i.toneMapping),{isWebGL2:c,shaderID:q,shaderType:b.type,shaderName:b.name,vertexShader:z,fragmentShader:j,defines:b.defines,customVertexShaderID:ue,customFragmentShaderID:Se,isRawShaderMaterial:b.isRawShaderMaterial===!0,glslVersion:b.glslVersion,precision:p,batching:Le,instancing:De,instancingColor:De&&ie.instanceColor!==null,supportsVertexTextures:u,outputColorSpace:ge===null?i.outputColorSpace:ge.isXRRenderTarget===!0?ge.texture.colorSpace:sn,map:_e,matcap:We,envMap:F,envMapMode:F&&Y.mapping,envMapCubeUVHeight:X,aoMap:pt,lightMap:Ee,bumpMap:Te,normalMap:me,displacementMap:u&&Qe,emissiveMap:Ie,normalMapObjectSpace:me&&b.normalMapType===rh,normalMapTangentSpace:me&&b.normalMapType===Ld,metalnessMap:E,roughnessMap:S,anisotropy:N,anisotropyMap:ce,clearcoat:ee,clearcoatMap:fe,clearcoatNormalMap:Me,clearcoatRoughnessMap:Fe,iridescence:J,iridescenceMap:K,iridescenceThicknessMap:qe,sheen:Q,sheenColorMap:w,sheenRoughnessMap:$,specularMap:oe,specularColorMap:ne,specularIntensityMap:ye,transmission:xe,transmissionMap:ze,thicknessMap:Xe,gradientMap:ke,opaque:b.transparent===!1&&b.blending===Li,alphaMap:ae,alphaTest:R,alphaHash:se,combine:b.combine,mapUv:_e&&g(b.map.channel),aoMapUv:pt&&g(b.aoMap.channel),lightMapUv:Ee&&g(b.lightMap.channel),bumpMapUv:Te&&g(b.bumpMap.channel),normalMapUv:me&&g(b.normalMap.channel),displacementMapUv:Qe&&g(b.displacementMap.channel),emissiveMapUv:Ie&&g(b.emissiveMap.channel),metalnessMapUv:E&&g(b.metalnessMap.channel),roughnessMapUv:S&&g(b.roughnessMap.channel),anisotropyMapUv:ce&&g(b.anisotropyMap.channel),clearcoatMapUv:fe&&g(b.clearcoatMap.channel),clearcoatNormalMapUv:Me&&g(b.clearcoatNormalMap.channel),clearcoatRoughnessMapUv:Fe&&g(b.clearcoatRoughnessMap.channel),iridescenceMapUv:K&&g(b.iridescenceMap.channel),iridescenceThicknessMapUv:qe&&g(b.iridescenceThicknessMap.channel),sheenColorMapUv:w&&g(b.sheenColorMap.channel),sheenRoughnessMapUv:$&&g(b.sheenRoughnessMap.channel),specularMapUv:oe&&g(b.specularMap.channel),specularColorMapUv:ne&&g(b.specularColorMap.channel),specularIntensityMapUv:ye&&g(b.specularIntensityMap.channel),transmissionMapUv:ze&&g(b.transmissionMap.channel),thicknessMapUv:Xe&&g(b.thicknessMap.channel),alphaMapUv:ae&&g(b.alphaMap.channel),vertexTangents:!!P.attributes.tangent&&(me||N),vertexColors:b.vertexColors,vertexAlphas:b.vertexColors===!0&&!!P.attributes.color&&P.attributes.color.itemSize===4,vertexUv1s:ve,vertexUv2s:be,vertexUv3s:Ye,pointsUvs:ie.isPoints===!0&&!!P.attributes.uv&&(_e||ae),fog:!!D,useFog:b.fog===!0,fogExp2:D&&D.isFogExp2,flatShading:b.flatShading===!0,sizeAttenuation:b.sizeAttenuation===!0,logarithmicDepthBuffer:h,skinning:ie.isSkinnedMesh===!0,morphTargets:P.morphAttributes.position!==void 0,morphNormals:P.morphAttributes.normal!==void 0,morphColors:P.morphAttributes.color!==void 0,morphTargetsCount:te,morphTextureStride:he,numDirLights:v.directional.length,numPointLights:v.point.length,numSpotLights:v.spot.length,numSpotLightMaps:v.spotLightMap.length,numRectAreaLights:v.rectArea.length,numHemiLights:v.hemi.length,numDirLightShadows:v.directionalShadowMap.length,numPointLightShadows:v.pointShadowMap.length,numSpotLightShadows:v.spotShadowMap.length,numSpotLightShadowsWithMaps:v.numSpotLightShadowsWithMaps,numLightProbes:v.numLightProbes,numClippingPlanes:a.numPlanes,numClipIntersection:a.numIntersection,dithering:b.dithering,shadowMapEnabled:i.shadowMap.enabled&&k.length>0,shadowMapType:i.shadowMap.type,toneMapping:$e,useLegacyLights:i._useLegacyLights,decodeVideoTexture:_e&&b.map.isVideoTexture===!0&&je.getTransfer(b.map.colorSpace)===et,premultipliedAlpha:b.premultipliedAlpha,doubleSided:b.side===Ut,flipSided:b.side===kt,useDepthPacking:b.depthPacking>=0,depthPacking:b.depthPacking||0,index0AttributeName:b.index0AttributeName,extensionDerivatives:re&&b.extensions.derivatives===!0,extensionFragDepth:re&&b.extensions.fragDepth===!0,extensionDrawBuffers:re&&b.extensions.drawBuffers===!0,extensionShaderTextureLOD:re&&b.extensions.shaderTextureLOD===!0,extensionClipCullDistance:re&&b.extensions.clipCullDistance&&n.has("WEBGL_clip_cull_distance"),rendererExtensionFragDepth:c||n.has("EXT_frag_depth"),rendererExtensionDrawBuffers:c||n.has("WEBGL_draw_buffers"),rendererExtensionShaderTextureLod:c||n.has("EXT_shader_texture_lod"),rendererExtensionParallelShaderCompile:n.has("KHR_parallel_shader_compile"),customProgramCacheKey:b.customProgramCacheKey()}}function f(b){let v=[];if(b.shaderID?v.push(b.shaderID):(v.push(b.customVertexShaderID),v.push(b.customFragmentShaderID)),b.defines!==void 0)for(let k in b.defines)v.push(k),v.push(b.defines[k]);return b.isRawShaderMaterial===!1&&(_(v,b),y(v,b),v.push(i.outputColorSpace)),v.push(b.customProgramCacheKey),v.join()}function _(b,v){b.push(v.precision),b.push(v.outputColorSpace),b.push(v.envMapMode),b.push(v.envMapCubeUVHeight),b.push(v.mapUv),b.push(v.alphaMapUv),b.push(v.lightMapUv),b.push(v.aoMapUv),b.push(v.bumpMapUv),b.push(v.normalMapUv),b.push(v.displacementMapUv),b.push(v.emissiveMapUv),b.push(v.metalnessMapUv),b.push(v.roughnessMapUv),b.push(v.anisotropyMapUv),b.push(v.clearcoatMapUv),b.push(v.clearcoatNormalMapUv),b.push(v.clearcoatRoughnessMapUv),b.push(v.iridescenceMapUv),b.push(v.iridescenceThicknessMapUv),b.push(v.sheenColorMapUv),b.push(v.sheenRoughnessMapUv),b.push(v.specularMapUv),b.push(v.specularColorMapUv),b.push(v.specularIntensityMapUv),b.push(v.transmissionMapUv),b.push(v.thicknessMapUv),b.push(v.combine),b.push(v.fogExp2),b.push(v.sizeAttenuation),b.push(v.morphTargetsCount),b.push(v.morphAttributeCount),b.push(v.numDirLights),b.push(v.numPointLights),b.push(v.numSpotLights),b.push(v.numSpotLightMaps),b.push(v.numHemiLights),b.push(v.numRectAreaLights),b.push(v.numDirLightShadows),b.push(v.numPointLightShadows),b.push(v.numSpotLightShadows),b.push(v.numSpotLightShadowsWithMaps),b.push(v.numLightProbes),b.push(v.shadowMapType),b.push(v.toneMapping),b.push(v.numClippingPlanes),b.push(v.numClipIntersection),b.push(v.depthPacking)}function y(b,v){o.disableAll(),v.isWebGL2&&o.enable(0),v.supportsVertexTextures&&o.enable(1),v.instancing&&o.enable(2),v.instancingColor&&o.enable(3),v.matcap&&o.enable(4),v.envMap&&o.enable(5),v.normalMapObjectSpace&&o.enable(6),v.normalMapTangentSpace&&o.enable(7),v.clearcoat&&o.enable(8),v.iridescence&&o.enable(9),v.alphaTest&&o.enable(10),v.vertexColors&&o.enable(11),v.vertexAlphas&&o.enable(12),v.vertexUv1s&&o.enable(13),v.vertexUv2s&&o.enable(14),v.vertexUv3s&&o.enable(15),v.vertexTangents&&o.enable(16),v.anisotropy&&o.enable(17),v.alphaHash&&o.enable(18),v.batching&&o.enable(19),b.push(o.mask),o.disableAll(),v.fog&&o.enable(0),v.useFog&&o.enable(1),v.flatShading&&o.enable(2),v.logarithmicDepthBuffer&&o.enable(3),v.skinning&&o.enable(4),v.morphTargets&&o.enable(5),v.morphNormals&&o.enable(6),v.morphColors&&o.enable(7),v.premultipliedAlpha&&o.enable(8),v.shadowMapEnabled&&o.enable(9),v.useLegacyLights&&o.enable(10),v.doubleSided&&o.enable(11),v.flipSided&&o.enable(12),v.useDepthPacking&&o.enable(13),v.dithering&&o.enable(14),v.transmission&&o.enable(15),v.sheen&&o.enable(16),v.opaque&&o.enable(17),v.pointsUvs&&o.enable(18),v.decodeVideoTexture&&o.enable(19),b.push(o.mask)}function M(b){let v=x[b.type],k;if(v){let W=cn[v];k=Vh.clone(W.uniforms)}else k=b.uniforms;return k}function B(b,v){let k;for(let W=0,ie=d.length;W<ie;W++){let D=d[W];if(D.cacheKey===v){k=D,++k.usedTimes;break}}return k===void 0&&(k=new Qx(i,v,b,r),d.push(k)),k}function T(b){if(--b.usedTimes===0){let v=d.indexOf(b);d[v]=d[d.length-1],d.pop(),b.destroy()}}function A(b){l.remove(b)}function H(){l.dispose()}return{getParameters:m,getProgramCacheKey:f,getUniforms:M,acquireProgram:B,releaseProgram:T,releaseShaderCache:A,programs:d,dispose:H}}function n0(){let i=new WeakMap;function e(r){let a=i.get(r);return a===void 0&&(a={},i.set(r,a)),a}function t(r){i.delete(r)}function n(r,a,o){i.get(r)[a]=o}function s(){i=new WeakMap}return{get:e,remove:t,update:n,dispose:s}}function i0(i,e){return i.groupOrder!==e.groupOrder?i.groupOrder-e.groupOrder:i.renderOrder!==e.renderOrder?i.renderOrder-e.renderOrder:i.material.id!==e.material.id?i.material.id-e.material.id:i.z!==e.z?i.z-e.z:i.id-e.id}function ud(i,e){return i.groupOrder!==e.groupOrder?i.groupOrder-e.groupOrder:i.renderOrder!==e.renderOrder?i.renderOrder-e.renderOrder:i.z!==e.z?e.z-i.z:i.id-e.id}function hd(){let i=[],e=0,t=[],n=[],s=[];function r(){e=0,t.length=0,n.length=0,s.length=0}function a(h,u,p,x,g,m){let f=i[e];return f===void 0?(f={id:h.id,object:h,geometry:u,material:p,groupOrder:x,renderOrder:h.renderOrder,z:g,group:m},i[e]=f):(f.id=h.id,f.object=h,f.geometry=u,f.material=p,f.groupOrder=x,f.renderOrder=h.renderOrder,f.z=g,f.group=m),e++,f}function o(h,u,p,x,g,m){let f=a(h,u,p,x,g,m);p.transmission>0?n.push(f):p.transparent===!0?s.push(f):t.push(f)}function l(h,u,p,x,g,m){let f=a(h,u,p,x,g,m);p.transmission>0?n.unshift(f):p.transparent===!0?s.unshift(f):t.unshift(f)}function d(h,u){t.length>1&&t.sort(h||i0),n.length>1&&n.sort(u||ud),s.length>1&&s.sort(u||ud)}function c(){for(let h=e,u=i.length;h<u;h++){let p=i[h];if(p.id===null)break;p.id=null,p.object=null,p.geometry=null,p.material=null,p.group=null}}return{opaque:t,transmissive:n,transparent:s,init:r,push:o,unshift:l,finish:c,sort:d}}function s0(){let i=new WeakMap;function e(n,s){let r=i.get(n),a;return r===void 0?(a=new hd,i.set(n,[a])):s>=r.length?(a=new hd,r.push(a)):a=r[s],a}function t(){i=new WeakMap}return{get:e,dispose:t}}function r0(){let i={};return{get:function(e){if(i[e.id]!==void 0)return i[e.id];let t;switch(e.type){case"DirectionalLight":t={direction:new L,color:new Ge};break;case"SpotLight":t={position:new L,direction:new L,color:new Ge,distance:0,coneCos:0,penumbraCos:0,decay:0};break;case"PointLight":t={position:new L,color:new Ge,distance:0,decay:0};break;case"HemisphereLight":t={direction:new L,skyColor:new Ge,groundColor:new Ge};break;case"RectAreaLight":t={color:new Ge,position:new L,halfWidth:new L,halfHeight:new L};break}return i[e.id]=t,t}}}function a0(){let i={};return{get:function(e){if(i[e.id]!==void 0)return i[e.id];let t;switch(e.type){case"DirectionalLight":t={shadowBias:0,shadowNormalBias:0,shadowRadius:1,shadowMapSize:new we};break;case"SpotLight":t={shadowBias:0,shadowNormalBias:0,shadowRadius:1,shadowMapSize:new we};break;case"PointLight":t={shadowBias:0,shadowNormalBias:0,shadowRadius:1,shadowMapSize:new we,shadowCameraNear:1,shadowCameraFar:1e3};break}return i[e.id]=t,t}}}var o0=0;function l0(i,e){return(e.castShadow?2:0)-(i.castShadow?2:0)+(e.map?1:0)-(i.map?1:0)}function d0(i,e){let t=new r0,n=a0(),s={version:0,hash:{directionalLength:-1,pointLength:-1,spotLength:-1,rectAreaLength:-1,hemiLength:-1,numDirectionalShadows:-1,numPointShadows:-1,numSpotShadows:-1,numSpotMaps:-1,numLightProbes:-1},ambient:[0,0,0],probe:[],directional:[],directionalShadow:[],directionalShadowMap:[],directionalShadowMatrix:[],spot:[],spotLightMap:[],spotShadow:[],spotShadowMap:[],spotLightMatrix:[],rectArea:[],rectAreaLTC1:null,rectAreaLTC2:null,point:[],pointShadow:[],pointShadowMap:[],pointShadowMatrix:[],hemi:[],numSpotLightShadowsWithMaps:0,numLightProbes:0};for(let c=0;c<9;c++)s.probe.push(new L);let r=new L,a=new Ke,o=new Ke;function l(c,h){let u=0,p=0,x=0;for(let W=0;W<9;W++)s.probe[W].set(0,0,0);let g=0,m=0,f=0,_=0,y=0,M=0,B=0,T=0,A=0,H=0,b=0;c.sort(l0);let v=h===!0?Math.PI:1;for(let W=0,ie=c.length;W<ie;W++){let D=c[W],P=D.color,V=D.intensity,Y=D.distance,X=D.shadow&&D.shadow.map?D.shadow.map.texture:null;if(D.isAmbientLight)u+=P.r*V*v,p+=P.g*V*v,x+=P.b*V*v;else if(D.isLightProbe){for(let q=0;q<9;q++)s.probe[q].addScaledVector(D.sh.coefficients[q],V);b++}else if(D.isDirectionalLight){let q=t.get(D);if(q.color.copy(D.color).multiplyScalar(D.intensity*v),D.castShadow){let Z=D.shadow,te=n.get(D);te.shadowBias=Z.bias,te.shadowNormalBias=Z.normalBias,te.shadowRadius=Z.radius,te.shadowMapSize=Z.mapSize,s.directionalShadow[g]=te,s.directionalShadowMap[g]=X,s.directionalShadowMatrix[g]=D.shadow.matrix,M++}s.directional[g]=q,g++}else if(D.isSpotLight){let q=t.get(D);q.position.setFromMatrixPosition(D.matrixWorld),q.color.copy(P).multiplyScalar(V*v),q.distance=Y,q.coneCos=Math.cos(D.angle),q.penumbraCos=Math.cos(D.angle*(1-D.penumbra)),q.decay=D.decay,s.spot[f]=q;let Z=D.shadow;if(D.map&&(s.spotLightMap[A]=D.map,A++,Z.updateMatrices(D),D.castShadow&&H++),s.spotLightMatrix[f]=Z.matrix,D.castShadow){let te=n.get(D);te.shadowBias=Z.bias,te.shadowNormalBias=Z.normalBias,te.shadowRadius=Z.radius,te.shadowMapSize=Z.mapSize,s.spotShadow[f]=te,s.spotShadowMap[f]=X,T++}f++}else if(D.isRectAreaLight){let q=t.get(D);q.color.copy(P).multiplyScalar(V),q.halfWidth.set(D.width*.5,0,0),q.halfHeight.set(0,D.height*.5,0),s.rectArea[_]=q,_++}else if(D.isPointLight){let q=t.get(D);if(q.color.copy(D.color).multiplyScalar(D.intensity*v),q.distance=D.distance,q.decay=D.decay,D.castShadow){let Z=D.shadow,te=n.get(D);te.shadowBias=Z.bias,te.shadowNormalBias=Z.normalBias,te.shadowRadius=Z.radius,te.shadowMapSize=Z.mapSize,te.shadowCameraNear=Z.camera.near,te.shadowCameraFar=Z.camera.far,s.pointShadow[m]=te,s.pointShadowMap[m]=X,s.pointShadowMatrix[m]=D.shadow.matrix,B++}s.point[m]=q,m++}else if(D.isHemisphereLight){let q=t.get(D);q.skyColor.copy(D.color).multiplyScalar(V*v),q.groundColor.copy(D.groundColor).multiplyScalar(V*v),s.hemi[y]=q,y++}}_>0&&(e.isWebGL2?i.has("OES_texture_float_linear")===!0?(s.rectAreaLTC1=de.LTC_FLOAT_1,s.rectAreaLTC2=de.LTC_FLOAT_2):(s.rectAreaLTC1=de.LTC_HALF_1,s.rectAreaLTC2=de.LTC_HALF_2):i.has("OES_texture_float_linear")===!0?(s.rectAreaLTC1=de.LTC_FLOAT_1,s.rectAreaLTC2=de.LTC_FLOAT_2):i.has("OES_texture_half_float_linear")===!0?(s.rectAreaLTC1=de.LTC_HALF_1,s.rectAreaLTC2=de.LTC_HALF_2):console.error("THREE.WebGLRenderer: Unable to use RectAreaLight. Missing WebGL extensions.")),s.ambient[0]=u,s.ambient[1]=p,s.ambient[2]=x;let k=s.hash;(k.directionalLength!==g||k.pointLength!==m||k.spotLength!==f||k.rectAreaLength!==_||k.hemiLength!==y||k.numDirectionalShadows!==M||k.numPointShadows!==B||k.numSpotShadows!==T||k.numSpotMaps!==A||k.numLightProbes!==b)&&(s.directional.length=g,s.spot.length=f,s.rectArea.length=_,s.point.length=m,s.hemi.length=y,s.directionalShadow.length=M,s.directionalShadowMap.length=M,s.pointShadow.length=B,s.pointShadowMap.length=B,s.spotShadow.length=T,s.spotShadowMap.length=T,s.directionalShadowMatrix.length=M,s.pointShadowMatrix.length=B,s.spotLightMatrix.length=T+A-H,s.spotLightMap.length=A,s.numSpotLightShadowsWithMaps=H,s.numLightProbes=b,k.directionalLength=g,k.pointLength=m,k.spotLength=f,k.rectAreaLength=_,k.hemiLength=y,k.numDirectionalShadows=M,k.numPointShadows=B,k.numSpotShadows=T,k.numSpotMaps=A,k.numLightProbes=b,s.version=o0++)}function d(c,h){let u=0,p=0,x=0,g=0,m=0,f=h.matrixWorldInverse;for(let _=0,y=c.length;_<y;_++){let M=c[_];if(M.isDirectionalLight){let B=s.directional[u];B.direction.setFromMatrixPosition(M.matrixWorld),r.setFromMatrixPosition(M.target.matrixWorld),B.direction.sub(r),B.direction.transformDirection(f),u++}else if(M.isSpotLight){let B=s.spot[x];B.position.setFromMatrixPosition(M.matrixWorld),B.position.applyMatrix4(f),B.direction.setFromMatrixPosition(M.matrixWorld),r.setFromMatrixPosition(M.target.matrixWorld),B.direction.sub(r),B.direction.transformDirection(f),x++}else if(M.isRectAreaLight){let B=s.rectArea[g];B.position.setFromMatrixPosition(M.matrixWorld),B.position.applyMatrix4(f),o.identity(),a.copy(M.matrixWorld),a.premultiply(f),o.extractRotation(a),B.halfWidth.set(M.width*.5,0,0),B.halfHeight.set(0,M.height*.5,0),B.halfWidth.applyMatrix4(o),B.halfHeight.applyMatrix4(o),g++}else if(M.isPointLight){let B=s.point[p];B.position.setFromMatrixPosition(M.matrixWorld),B.position.applyMatrix4(f),p++}else if(M.isHemisphereLight){let B=s.hemi[m];B.direction.setFromMatrixPosition(M.matrixWorld),B.direction.transformDirection(f),m++}}}return{setup:l,setupView:d,state:s}}function pd(i,e){let t=new d0(i,e),n=[],s=[];function r(){n.length=0,s.length=0}function a(h){n.push(h)}function o(h){s.push(h)}function l(h){t.setup(n,h)}function d(h){t.setupView(n,h)}return{init:r,state:{lightsArray:n,shadowsArray:s,lights:t},setupLights:l,setupLightsView:d,pushLight:a,pushShadow:o}}function c0(i,e){let t=new WeakMap;function n(r,a=0){let o=t.get(r),l;return o===void 0?(l=new pd(i,e),t.set(r,[l])):a>=o.length?(l=new pd(i,e),o.push(l)):l=o[a],l}function s(){t=new WeakMap}return{get:n,dispose:s}}var Ha=class extends Un{constructor(e){super(),this.isMeshDepthMaterial=!0,this.type="MeshDepthMaterial",this.depthPacking=ih,this.map=null,this.alphaMap=null,this.displacementMap=null,this.displacementScale=1,this.displacementBias=0,this.wireframe=!1,this.wireframeLinewidth=1,this.setValues(e)}copy(e){return super.copy(e),this.depthPacking=e.depthPacking,this.map=e.map,this.alphaMap=e.alphaMap,this.displacementMap=e.displacementMap,this.displacementScale=e.displacementScale,this.displacementBias=e.displacementBias,this.wireframe=e.wireframe,this.wireframeLinewidth=e.wireframeLinewidth,this}},Ga=class extends Un{constructor(e){super(),this.isMeshDistanceMaterial=!0,this.type="MeshDistanceMaterial",this.map=null,this.alphaMap=null,this.displacementMap=null,this.displacementScale=1,this.displacementBias=0,this.setValues(e)}copy(e){return super.copy(e),this.map=e.map,this.alphaMap=e.alphaMap,this.displacementMap=e.displacementMap,this.displacementScale=e.displacementScale,this.displacementBias=e.displacementBias,this}},u0=`void main() {
	gl_Position = vec4( position, 1.0 );
}`,h0=`uniform sampler2D shadow_pass;
uniform vec2 resolution;
uniform float radius;
#include <packing>
void main() {
	const float samples = float( VSM_SAMPLES );
	float mean = 0.0;
	float squared_mean = 0.0;
	float uvStride = samples <= 1.0 ? 0.0 : 2.0 / ( samples - 1.0 );
	float uvStart = samples <= 1.0 ? 0.0 : - 1.0;
	for ( float i = 0.0; i < samples; i ++ ) {
		float uvOffset = uvStart + i * uvStride;
		#ifdef HORIZONTAL_PASS
			vec2 distribution = unpackRGBATo2Half( texture2D( shadow_pass, ( gl_FragCoord.xy + vec2( uvOffset, 0.0 ) * radius ) / resolution ) );
			mean += distribution.x;
			squared_mean += distribution.y * distribution.y + distribution.x * distribution.x;
		#else
			float depth = unpackRGBAToDepth( texture2D( shadow_pass, ( gl_FragCoord.xy + vec2( 0.0, uvOffset ) * radius ) / resolution ) );
			mean += depth;
			squared_mean += depth * depth;
		#endif
	}
	mean = mean / samples;
	squared_mean = squared_mean / samples;
	float std_dev = sqrt( squared_mean - mean * mean );
	gl_FragColor = pack2HalfToRGBA( vec2( mean, std_dev ) );
}`;function p0(i,e,t){let n=new as,s=new we,r=new we,a=new St,o=new Ha({depthPacking:sh}),l=new Ga,d={},c=t.maxTextureSize,h={[Fn]:kt,[kt]:Fn,[Ut]:Ut},u=new an({defines:{VSM_SAMPLES:8},uniforms:{shadow_pass:{value:null},resolution:{value:new we},radius:{value:4}},vertexShader:u0,fragmentShader:h0}),p=u.clone();p.defines.HORIZONTAL_PASS=1;let x=new At;x.setAttribute("position",new st(new Float32Array([-1,-1,.5,3,-1,.5,-1,3,.5]),3));let g=new tt(x,u),m=this;this.enabled=!1,this.autoUpdate=!0,this.needsUpdate=!1,this.type=Ed;let f=this.type;this.render=function(T,A,H){if(m.enabled===!1||m.autoUpdate===!1&&m.needsUpdate===!1||T.length===0)return;let b=i.getRenderTarget(),v=i.getActiveCubeFace(),k=i.getActiveMipmapLevel(),W=i.state;W.setBlending(In),W.buffers.color.setClear(1,1,1,1),W.buffers.depth.setTest(!0),W.setScissorTest(!1);let ie=f!==Cn&&this.type===Cn,D=f===Cn&&this.type!==Cn;for(let P=0,V=T.length;P<V;P++){let Y=T[P],X=Y.shadow;if(X===void 0){console.warn("THREE.WebGLShadowMap:",Y,"has no shadow.");continue}if(X.autoUpdate===!1&&X.needsUpdate===!1)continue;s.copy(X.mapSize);let q=X.getFrameExtents();if(s.multiply(q),r.copy(X.mapSize),(s.x>c||s.y>c)&&(s.x>c&&(r.x=Math.floor(c/q.x),s.x=r.x*q.x,X.mapSize.x=r.x),s.y>c&&(r.y=Math.floor(c/q.y),s.y=r.y*q.y,X.mapSize.y=r.y)),X.map===null||ie===!0||D===!0){let te=this.type!==Cn?{minFilter:lt,magFilter:lt}:{};X.map!==null&&X.map.dispose(),X.map=new rn(s.x,s.y,te),X.map.texture.name=Y.name+".shadowMap",X.camera.updateProjectionMatrix()}i.setRenderTarget(X.map),i.clear();let Z=X.getViewportCount();for(let te=0;te<Z;te++){let he=X.getViewport(te);a.set(r.x*he.x,r.y*he.y,r.x*he.z,r.y*he.w),W.viewport(a),X.updateMatrices(Y,te),n=X.getFrustum(),M(A,H,X.camera,Y,this.type)}X.isPointLightShadow!==!0&&this.type===Cn&&_(X,H),X.needsUpdate=!1}f=this.type,m.needsUpdate=!1,i.setRenderTarget(b,v,k)};function _(T,A){let H=e.update(g);u.defines.VSM_SAMPLES!==T.blurSamples&&(u.defines.VSM_SAMPLES=T.blurSamples,p.defines.VSM_SAMPLES=T.blurSamples,u.needsUpdate=!0,p.needsUpdate=!0),T.mapPass===null&&(T.mapPass=new rn(s.x,s.y)),u.uniforms.shadow_pass.value=T.map.texture,u.uniforms.resolution.value=T.mapSize,u.uniforms.radius.value=T.radius,i.setRenderTarget(T.mapPass),i.clear(),i.renderBufferDirect(A,null,H,u,g,null),p.uniforms.shadow_pass.value=T.mapPass.texture,p.uniforms.resolution.value=T.mapSize,p.uniforms.radius.value=T.radius,i.setRenderTarget(T.map),i.clear(),i.renderBufferDirect(A,null,H,p,g,null)}function y(T,A,H,b){let v=null,k=H.isPointLight===!0?T.customDistanceMaterial:T.customDepthMaterial;if(k!==void 0)v=k;else if(v=H.isPointLight===!0?l:o,i.localClippingEnabled&&A.clipShadows===!0&&Array.isArray(A.clippingPlanes)&&A.clippingPlanes.length!==0||A.displacementMap&&A.displacementScale!==0||A.alphaMap&&A.alphaTest>0||A.map&&A.alphaTest>0){let W=v.uuid,ie=A.uuid,D=d[W];D===void 0&&(D={},d[W]=D);let P=D[ie];P===void 0&&(P=v.clone(),D[ie]=P,A.addEventListener("dispose",B)),v=P}if(v.visible=A.visible,v.wireframe=A.wireframe,b===Cn?v.side=A.shadowSide!==null?A.shadowSide:A.side:v.side=A.shadowSide!==null?A.shadowSide:h[A.side],v.alphaMap=A.alphaMap,v.alphaTest=A.alphaTest,v.map=A.map,v.clipShadows=A.clipShadows,v.clippingPlanes=A.clippingPlanes,v.clipIntersection=A.clipIntersection,v.displacementMap=A.displacementMap,v.displacementScale=A.displacementScale,v.displacementBias=A.displacementBias,v.wireframeLinewidth=A.wireframeLinewidth,v.linewidth=A.linewidth,H.isPointLight===!0&&v.isMeshDistanceMaterial===!0){let W=i.properties.get(v);W.light=H}return v}function M(T,A,H,b,v){if(T.visible===!1)return;if(T.layers.test(A.layers)&&(T.isMesh||T.isLine||T.isPoints)&&(T.castShadow||T.receiveShadow&&v===Cn)&&(!T.frustumCulled||n.intersectsObject(T))){T.modelViewMatrix.multiplyMatrices(H.matrixWorldInverse,T.matrixWorld);let ie=e.update(T),D=T.material;if(Array.isArray(D)){let P=ie.groups;for(let V=0,Y=P.length;V<Y;V++){let X=P[V],q=D[X.materialIndex];if(q&&q.visible){let Z=y(T,q,b,v);T.onBeforeShadow(i,T,A,H,ie,Z,X),i.renderBufferDirect(H,null,ie,Z,T,X),T.onAfterShadow(i,T,A,H,ie,Z,X)}}}else if(D.visible){let P=y(T,D,b,v);T.onBeforeShadow(i,T,A,H,ie,P,null),i.renderBufferDirect(H,null,ie,P,T,null),T.onAfterShadow(i,T,A,H,ie,P,null)}}let W=T.children;for(let ie=0,D=W.length;ie<D;ie++)M(W[ie],A,H,b,v)}function B(T){T.target.removeEventListener("dispose",B);for(let H in d){let b=d[H],v=T.target.uuid;v in b&&(b[v].dispose(),delete b[v])}}}function f0(i,e,t){let n=t.isWebGL2;function s(){let R=!1,se=new St,re=null,ve=new St(0,0,0,0);return{setMask:function(be){re!==be&&!R&&(i.colorMask(be,be,be,be),re=be)},setLocked:function(be){R=be},setClear:function(be,Ye,$e,ft,Tt){Tt===!0&&(be*=ft,Ye*=ft,$e*=ft),se.set(be,Ye,$e,ft),ve.equals(se)===!1&&(i.clearColor(be,Ye,$e,ft),ve.copy(se))},reset:function(){R=!1,re=null,ve.set(-1,0,0,0)}}}function r(){let R=!1,se=null,re=null,ve=null;return{setTest:function(be){be?Le(i.DEPTH_TEST):_e(i.DEPTH_TEST)},setMask:function(be){se!==be&&!R&&(i.depthMask(be),se=be)},setFunc:function(be){if(re!==be){switch(be){case Pu:i.depthFunc(i.NEVER);break;case Fu:i.depthFunc(i.ALWAYS);break;case Nu:i.depthFunc(i.LESS);break;case js:i.depthFunc(i.LEQUAL);break;case Uu:i.depthFunc(i.EQUAL);break;case Ou:i.depthFunc(i.GEQUAL);break;case ku:i.depthFunc(i.GREATER);break;case Hu:i.depthFunc(i.NOTEQUAL);break;default:i.depthFunc(i.LEQUAL)}re=be}},setLocked:function(be){R=be},setClear:function(be){ve!==be&&(i.clearDepth(be),ve=be)},reset:function(){R=!1,se=null,re=null,ve=null}}}function a(){let R=!1,se=null,re=null,ve=null,be=null,Ye=null,$e=null,ft=null,Tt=null;return{setTest:function(Ze){R||(Ze?Le(i.STENCIL_TEST):_e(i.STENCIL_TEST))},setMask:function(Ze){se!==Ze&&!R&&(i.stencilMask(Ze),se=Ze)},setFunc:function(Ze,Rt,dn){(re!==Ze||ve!==Rt||be!==dn)&&(i.stencilFunc(Ze,Rt,dn),re=Ze,ve=Rt,be=dn)},setOp:function(Ze,Rt,dn){(Ye!==Ze||$e!==Rt||ft!==dn)&&(i.stencilOp(Ze,Rt,dn),Ye=Ze,$e=Rt,ft=dn)},setLocked:function(Ze){R=Ze},setClear:function(Ze){Tt!==Ze&&(i.clearStencil(Ze),Tt=Ze)},reset:function(){R=!1,se=null,re=null,ve=null,be=null,Ye=null,$e=null,ft=null,Tt=null}}}let o=new s,l=new r,d=new a,c=new WeakMap,h=new WeakMap,u={},p={},x=new WeakMap,g=[],m=null,f=!1,_=null,y=null,M=null,B=null,T=null,A=null,H=null,b=new Ge(0,0,0),v=0,k=!1,W=null,ie=null,D=null,P=null,V=null,Y=i.getParameter(i.MAX_COMBINED_TEXTURE_IMAGE_UNITS),X=!1,q=0,Z=i.getParameter(i.VERSION);Z.indexOf("WebGL")!==-1?(q=parseFloat(/^WebGL (\d)/.exec(Z)[1]),X=q>=1):Z.indexOf("OpenGL ES")!==-1&&(q=parseFloat(/^OpenGL ES (\d)/.exec(Z)[1]),X=q>=2);let te=null,he={},z=i.getParameter(i.SCISSOR_BOX),j=i.getParameter(i.VIEWPORT),ue=new St().fromArray(z),Se=new St().fromArray(j);function ge(R,se,re,ve){let be=new Uint8Array(4),Ye=i.createTexture();i.bindTexture(R,Ye),i.texParameteri(R,i.TEXTURE_MIN_FILTER,i.NEAREST),i.texParameteri(R,i.TEXTURE_MAG_FILTER,i.NEAREST);for(let $e=0;$e<re;$e++)n&&(R===i.TEXTURE_3D||R===i.TEXTURE_2D_ARRAY)?i.texImage3D(se,0,i.RGBA,1,1,ve,0,i.RGBA,i.UNSIGNED_BYTE,be):i.texImage2D(se+$e,0,i.RGBA,1,1,0,i.RGBA,i.UNSIGNED_BYTE,be);return Ye}let De={};De[i.TEXTURE_2D]=ge(i.TEXTURE_2D,i.TEXTURE_2D,1),De[i.TEXTURE_CUBE_MAP]=ge(i.TEXTURE_CUBE_MAP,i.TEXTURE_CUBE_MAP_POSITIVE_X,6),n&&(De[i.TEXTURE_2D_ARRAY]=ge(i.TEXTURE_2D_ARRAY,i.TEXTURE_2D_ARRAY,1,1),De[i.TEXTURE_3D]=ge(i.TEXTURE_3D,i.TEXTURE_3D,1,1)),o.setClear(0,0,0,1),l.setClear(1),d.setClear(0),Le(i.DEPTH_TEST),l.setFunc(js),Ie(!1),E(Yo),Le(i.CULL_FACE),me(In);function Le(R){u[R]!==!0&&(i.enable(R),u[R]=!0)}function _e(R){u[R]!==!1&&(i.disable(R),u[R]=!1)}function We(R,se){return p[R]!==se?(i.bindFramebuffer(R,se),p[R]=se,n&&(R===i.DRAW_FRAMEBUFFER&&(p[i.FRAMEBUFFER]=se),R===i.FRAMEBUFFER&&(p[i.DRAW_FRAMEBUFFER]=se)),!0):!1}function F(R,se){let re=g,ve=!1;if(R)if(re=x.get(se),re===void 0&&(re=[],x.set(se,re)),R.isWebGLMultipleRenderTargets){let be=R.texture;if(re.length!==be.length||re[0]!==i.COLOR_ATTACHMENT0){for(let Ye=0,$e=be.length;Ye<$e;Ye++)re[Ye]=i.COLOR_ATTACHMENT0+Ye;re.length=be.length,ve=!0}}else re[0]!==i.COLOR_ATTACHMENT0&&(re[0]=i.COLOR_ATTACHMENT0,ve=!0);else re[0]!==i.BACK&&(re[0]=i.BACK,ve=!0);ve&&(t.isWebGL2?i.drawBuffers(re):e.get("WEBGL_draw_buffers").drawBuffersWEBGL(re))}function pt(R){return m!==R?(i.useProgram(R),m=R,!0):!1}let Ee={[Yn]:i.FUNC_ADD,[Su]:i.FUNC_SUBTRACT,[bu]:i.FUNC_REVERSE_SUBTRACT};if(n)Ee[Ko]=i.MIN,Ee[Jo]=i.MAX;else{let R=e.get("EXT_blend_minmax");R!==null&&(Ee[Ko]=R.MIN_EXT,Ee[Jo]=R.MAX_EXT)}let Te={[Cu]:i.ZERO,[Eu]:i.ONE,[vu]:i.SRC_COLOR,[va]:i.SRC_ALPHA,[Ru]:i.SRC_ALPHA_SATURATE,[wu]:i.DST_COLOR,[Mu]:i.DST_ALPHA,[_u]:i.ONE_MINUS_SRC_COLOR,[_a]:i.ONE_MINUS_SRC_ALPHA,[Tu]:i.ONE_MINUS_DST_COLOR,[Au]:i.ONE_MINUS_DST_ALPHA,[Bu]:i.CONSTANT_COLOR,[Du]:i.ONE_MINUS_CONSTANT_COLOR,[Lu]:i.CONSTANT_ALPHA,[Iu]:i.ONE_MINUS_CONSTANT_ALPHA};function me(R,se,re,ve,be,Ye,$e,ft,Tt,Ze){if(R===In){f===!0&&(_e(i.BLEND),f=!1);return}if(f===!1&&(Le(i.BLEND),f=!0),R!==yu){if(R!==_||Ze!==k){if((y!==Yn||T!==Yn)&&(i.blendEquation(i.FUNC_ADD),y=Yn,T=Yn),Ze)switch(R){case Li:i.blendFuncSeparate(i.ONE,i.ONE_MINUS_SRC_ALPHA,i.ONE,i.ONE_MINUS_SRC_ALPHA);break;case $s:i.blendFunc(i.ONE,i.ONE);break;case $o:i.blendFuncSeparate(i.ZERO,i.ONE_MINUS_SRC_COLOR,i.ZERO,i.ONE);break;case jo:i.blendFuncSeparate(i.ZERO,i.SRC_COLOR,i.ZERO,i.SRC_ALPHA);break;default:console.error("THREE.WebGLState: Invalid blending: ",R);break}else switch(R){case Li:i.blendFuncSeparate(i.SRC_ALPHA,i.ONE_MINUS_SRC_ALPHA,i.ONE,i.ONE_MINUS_SRC_ALPHA);break;case $s:i.blendFunc(i.SRC_ALPHA,i.ONE);break;case $o:i.blendFuncSeparate(i.ZERO,i.ONE_MINUS_SRC_COLOR,i.ZERO,i.ONE);break;case jo:i.blendFunc(i.ZERO,i.SRC_COLOR);break;default:console.error("THREE.WebGLState: Invalid blending: ",R);break}M=null,B=null,A=null,H=null,b.set(0,0,0),v=0,_=R,k=Ze}return}be=be||se,Ye=Ye||re,$e=$e||ve,(se!==y||be!==T)&&(i.blendEquationSeparate(Ee[se],Ee[be]),y=se,T=be),(re!==M||ve!==B||Ye!==A||$e!==H)&&(i.blendFuncSeparate(Te[re],Te[ve],Te[Ye],Te[$e]),M=re,B=ve,A=Ye,H=$e),(ft.equals(b)===!1||Tt!==v)&&(i.blendColor(ft.r,ft.g,ft.b,Tt),b.copy(ft),v=Tt),_=R,k=!1}function Qe(R,se){R.side===Ut?_e(i.CULL_FACE):Le(i.CULL_FACE);let re=R.side===kt;se&&(re=!re),Ie(re),R.blending===Li&&R.transparent===!1?me(In):me(R.blending,R.blendEquation,R.blendSrc,R.blendDst,R.blendEquationAlpha,R.blendSrcAlpha,R.blendDstAlpha,R.blendColor,R.blendAlpha,R.premultipliedAlpha),l.setFunc(R.depthFunc),l.setTest(R.depthTest),l.setMask(R.depthWrite),o.setMask(R.colorWrite);let ve=R.stencilWrite;d.setTest(ve),ve&&(d.setMask(R.stencilWriteMask),d.setFunc(R.stencilFunc,R.stencilRef,R.stencilFuncMask),d.setOp(R.stencilFail,R.stencilZFail,R.stencilZPass)),N(R.polygonOffset,R.polygonOffsetFactor,R.polygonOffsetUnits),R.alphaToCoverage===!0?Le(i.SAMPLE_ALPHA_TO_COVERAGE):_e(i.SAMPLE_ALPHA_TO_COVERAGE)}function Ie(R){W!==R&&(R?i.frontFace(i.CW):i.frontFace(i.CCW),W=R)}function E(R){R!==mu?(Le(i.CULL_FACE),R!==ie&&(R===Yo?i.cullFace(i.BACK):R===xu?i.cullFace(i.FRONT):i.cullFace(i.FRONT_AND_BACK))):_e(i.CULL_FACE),ie=R}function S(R){R!==D&&(X&&i.lineWidth(R),D=R)}function N(R,se,re){R?(Le(i.POLYGON_OFFSET_FILL),(P!==se||V!==re)&&(i.polygonOffset(se,re),P=se,V=re)):_e(i.POLYGON_OFFSET_FILL)}function ee(R){R?Le(i.SCISSOR_TEST):_e(i.SCISSOR_TEST)}function J(R){R===void 0&&(R=i.TEXTURE0+Y-1),te!==R&&(i.activeTexture(R),te=R)}function Q(R,se,re){re===void 0&&(te===null?re=i.TEXTURE0+Y-1:re=te);let ve=he[re];ve===void 0&&(ve={type:void 0,texture:void 0},he[re]=ve),(ve.type!==R||ve.texture!==se)&&(te!==re&&(i.activeTexture(re),te=re),i.bindTexture(R,se||De[R]),ve.type=R,ve.texture=se)}function xe(){let R=he[te];R!==void 0&&R.type!==void 0&&(i.bindTexture(R.type,null),R.type=void 0,R.texture=void 0)}function ce(){try{i.compressedTexImage2D.apply(i,arguments)}catch(R){console.error("THREE.WebGLState:",R)}}function fe(){try{i.compressedTexImage3D.apply(i,arguments)}catch(R){console.error("THREE.WebGLState:",R)}}function Me(){try{i.texSubImage2D.apply(i,arguments)}catch(R){console.error("THREE.WebGLState:",R)}}function Fe(){try{i.texSubImage3D.apply(i,arguments)}catch(R){console.error("THREE.WebGLState:",R)}}function K(){try{i.compressedTexSubImage2D.apply(i,arguments)}catch(R){console.error("THREE.WebGLState:",R)}}function qe(){try{i.compressedTexSubImage3D.apply(i,arguments)}catch(R){console.error("THREE.WebGLState:",R)}}function w(){try{i.texStorage2D.apply(i,arguments)}catch(R){console.error("THREE.WebGLState:",R)}}function $(){try{i.texStorage3D.apply(i,arguments)}catch(R){console.error("THREE.WebGLState:",R)}}function oe(){try{i.texImage2D.apply(i,arguments)}catch(R){console.error("THREE.WebGLState:",R)}}function ne(){try{i.texImage3D.apply(i,arguments)}catch(R){console.error("THREE.WebGLState:",R)}}function ye(R){ue.equals(R)===!1&&(i.scissor(R.x,R.y,R.z,R.w),ue.copy(R))}function ze(R){Se.equals(R)===!1&&(i.viewport(R.x,R.y,R.z,R.w),Se.copy(R))}function Xe(R,se){let re=h.get(se);re===void 0&&(re=new WeakMap,h.set(se,re));let ve=re.get(R);ve===void 0&&(ve=i.getUniformBlockIndex(se,R.name),re.set(R,ve))}function ke(R,se){let ve=h.get(se).get(R);c.get(se)!==ve&&(i.uniformBlockBinding(se,ve,R.__bindingPointIndex),c.set(se,ve))}function ae(){i.disable(i.BLEND),i.disable(i.CULL_FACE),i.disable(i.DEPTH_TEST),i.disable(i.POLYGON_OFFSET_FILL),i.disable(i.SCISSOR_TEST),i.disable(i.STENCIL_TEST),i.disable(i.SAMPLE_ALPHA_TO_COVERAGE),i.blendEquation(i.FUNC_ADD),i.blendFunc(i.ONE,i.ZERO),i.blendFuncSeparate(i.ONE,i.ZERO,i.ONE,i.ZERO),i.blendColor(0,0,0,0),i.colorMask(!0,!0,!0,!0),i.clearColor(0,0,0,0),i.depthMask(!0),i.depthFunc(i.LESS),i.clearDepth(1),i.stencilMask(4294967295),i.stencilFunc(i.ALWAYS,0,4294967295),i.stencilOp(i.KEEP,i.KEEP,i.KEEP),i.clearStencil(0),i.cullFace(i.BACK),i.frontFace(i.CCW),i.polygonOffset(0,0),i.activeTexture(i.TEXTURE0),i.bindFramebuffer(i.FRAMEBUFFER,null),n===!0&&(i.bindFramebuffer(i.DRAW_FRAMEBUFFER,null),i.bindFramebuffer(i.READ_FRAMEBUFFER,null)),i.useProgram(null),i.lineWidth(1),i.scissor(0,0,i.canvas.width,i.canvas.height),i.viewport(0,0,i.canvas.width,i.canvas.height),u={},te=null,he={},p={},x=new WeakMap,g=[],m=null,f=!1,_=null,y=null,M=null,B=null,T=null,A=null,H=null,b=new Ge(0,0,0),v=0,k=!1,W=null,ie=null,D=null,P=null,V=null,ue.set(0,0,i.canvas.width,i.canvas.height),Se.set(0,0,i.canvas.width,i.canvas.height),o.reset(),l.reset(),d.reset()}return{buffers:{color:o,depth:l,stencil:d},enable:Le,disable:_e,bindFramebuffer:We,drawBuffers:F,useProgram:pt,setBlending:me,setMaterial:Qe,setFlipSided:Ie,setCullFace:E,setLineWidth:S,setPolygonOffset:N,setScissorTest:ee,activeTexture:J,bindTexture:Q,unbindTexture:xe,compressedTexImage2D:ce,compressedTexImage3D:fe,texImage2D:oe,texImage3D:ne,updateUBOMapping:Xe,uniformBlockBinding:ke,texStorage2D:w,texStorage3D:$,texSubImage2D:Me,texSubImage3D:Fe,compressedTexSubImage2D:K,compressedTexSubImage3D:qe,scissor:ye,viewport:ze,reset:ae}}function m0(i,e,t,n,s,r,a){let o=s.isWebGL2,l=e.has("WEBGL_multisampled_render_to_texture")?e.get("WEBGL_multisampled_render_to_texture"):null,d=typeof navigator>"u"?!1:/OculusBrowser/g.test(navigator.userAgent),c=new WeakMap,h,u=new WeakMap,p=!1;try{p=typeof OffscreenCanvas<"u"&&new OffscreenCanvas(1,1).getContext("2d")!==null}catch{}function x(E,S){return p?new OffscreenCanvas(E,S):ir("canvas")}function g(E,S,N,ee){let J=1;if((E.width>ee||E.height>ee)&&(J=ee/Math.max(E.width,E.height)),J<1||S===!0)if(typeof HTMLImageElement<"u"&&E instanceof HTMLImageElement||typeof HTMLCanvasElement<"u"&&E instanceof HTMLCanvasElement||typeof ImageBitmap<"u"&&E instanceof ImageBitmap){let Q=S?nr:Math.floor,xe=Q(J*E.width),ce=Q(J*E.height);h===void 0&&(h=x(xe,ce));let fe=N?x(xe,ce):h;return fe.width=xe,fe.height=ce,fe.getContext("2d").drawImage(E,0,0,xe,ce),console.warn("THREE.WebGLRenderer: Texture has been resized from ("+E.width+"x"+E.height+") to ("+xe+"x"+ce+")."),fe}else return"data"in E&&console.warn("THREE.WebGLRenderer: Image in DataTexture is too big ("+E.width+"x"+E.height+")."),E;return E}function m(E){return Ra(E.width)&&Ra(E.height)}function f(E){return o?!1:E.wrapS!==nn||E.wrapT!==nn||E.minFilter!==lt&&E.minFilter!==gt}function _(E,S){return E.generateMipmaps&&S&&E.minFilter!==lt&&E.minFilter!==gt}function y(E){i.generateMipmap(E)}function M(E,S,N,ee,J=!1){if(o===!1)return S;if(E!==null){if(i[E]!==void 0)return i[E];console.warn("THREE.WebGLRenderer: Attempt to use non-existing WebGL internal format '"+E+"'")}let Q=S;if(S===i.RED&&(N===i.FLOAT&&(Q=i.R32F),N===i.HALF_FLOAT&&(Q=i.R16F),N===i.UNSIGNED_BYTE&&(Q=i.R8)),S===i.RED_INTEGER&&(N===i.UNSIGNED_BYTE&&(Q=i.R8UI),N===i.UNSIGNED_SHORT&&(Q=i.R16UI),N===i.UNSIGNED_INT&&(Q=i.R32UI),N===i.BYTE&&(Q=i.R8I),N===i.SHORT&&(Q=i.R16I),N===i.INT&&(Q=i.R32I)),S===i.RG&&(N===i.FLOAT&&(Q=i.RG32F),N===i.HALF_FLOAT&&(Q=i.RG16F),N===i.UNSIGNED_BYTE&&(Q=i.RG8)),S===i.RGBA){let xe=J?Zs:je.getTransfer(ee);N===i.FLOAT&&(Q=i.RGBA32F),N===i.HALF_FLOAT&&(Q=i.RGBA16F),N===i.UNSIGNED_BYTE&&(Q=xe===et?i.SRGB8_ALPHA8:i.RGBA8),N===i.UNSIGNED_SHORT_4_4_4_4&&(Q=i.RGBA4),N===i.UNSIGNED_SHORT_5_5_5_1&&(Q=i.RGB5_A1)}return(Q===i.R16F||Q===i.R32F||Q===i.RG16F||Q===i.RG32F||Q===i.RGBA16F||Q===i.RGBA32F)&&e.get("EXT_color_buffer_float"),Q}function B(E,S,N){return _(E,N)===!0||E.isFramebufferTexture&&E.minFilter!==lt&&E.minFilter!==gt?Math.log2(Math.max(S.width,S.height))+1:E.mipmaps!==void 0&&E.mipmaps.length>0?E.mipmaps.length:E.isCompressedTexture&&Array.isArray(E.image)?S.mipmaps.length:1}function T(E){return E===lt||E===Zo||E===Xr?i.NEAREST:i.LINEAR}function A(E){let S=E.target;S.removeEventListener("dispose",A),b(S),S.isVideoTexture&&c.delete(S)}function H(E){let S=E.target;S.removeEventListener("dispose",H),k(S)}function b(E){let S=n.get(E);if(S.__webglInit===void 0)return;let N=E.source,ee=u.get(N);if(ee){let J=ee[S.__cacheKey];J.usedTimes--,J.usedTimes===0&&v(E),Object.keys(ee).length===0&&u.delete(N)}n.remove(E)}function v(E){let S=n.get(E);i.deleteTexture(S.__webglTexture);let N=E.source,ee=u.get(N);delete ee[S.__cacheKey],a.memory.textures--}function k(E){let S=E.texture,N=n.get(E),ee=n.get(S);if(ee.__webglTexture!==void 0&&(i.deleteTexture(ee.__webglTexture),a.memory.textures--),E.depthTexture&&E.depthTexture.dispose(),E.isWebGLCubeRenderTarget)for(let J=0;J<6;J++){if(Array.isArray(N.__webglFramebuffer[J]))for(let Q=0;Q<N.__webglFramebuffer[J].length;Q++)i.deleteFramebuffer(N.__webglFramebuffer[J][Q]);else i.deleteFramebuffer(N.__webglFramebuffer[J]);N.__webglDepthbuffer&&i.deleteRenderbuffer(N.__webglDepthbuffer[J])}else{if(Array.isArray(N.__webglFramebuffer))for(let J=0;J<N.__webglFramebuffer.length;J++)i.deleteFramebuffer(N.__webglFramebuffer[J]);else i.deleteFramebuffer(N.__webglFramebuffer);if(N.__webglDepthbuffer&&i.deleteRenderbuffer(N.__webglDepthbuffer),N.__webglMultisampledFramebuffer&&i.deleteFramebuffer(N.__webglMultisampledFramebuffer),N.__webglColorRenderbuffer)for(let J=0;J<N.__webglColorRenderbuffer.length;J++)N.__webglColorRenderbuffer[J]&&i.deleteRenderbuffer(N.__webglColorRenderbuffer[J]);N.__webglDepthRenderbuffer&&i.deleteRenderbuffer(N.__webglDepthRenderbuffer)}if(E.isWebGLMultipleRenderTargets)for(let J=0,Q=S.length;J<Q;J++){let xe=n.get(S[J]);xe.__webglTexture&&(i.deleteTexture(xe.__webglTexture),a.memory.textures--),n.remove(S[J])}n.remove(S),n.remove(E)}let W=0;function ie(){W=0}function D(){let E=W;return E>=s.maxTextures&&console.warn("THREE.WebGLTextures: Trying to use "+E+" texture units while this GPU supports only "+s.maxTextures),W+=1,E}function P(E){let S=[];return S.push(E.wrapS),S.push(E.wrapT),S.push(E.wrapR||0),S.push(E.magFilter),S.push(E.minFilter),S.push(E.anisotropy),S.push(E.internalFormat),S.push(E.format),S.push(E.type),S.push(E.generateMipmaps),S.push(E.premultiplyAlpha),S.push(E.flipY),S.push(E.unpackAlignment),S.push(E.colorSpace),S.join()}function V(E,S){let N=n.get(E);if(E.isVideoTexture&&Qe(E),E.isRenderTargetTexture===!1&&E.version>0&&N.__version!==E.version){let ee=E.image;if(ee===null)console.warn("THREE.WebGLRenderer: Texture marked for update but no image data found.");else if(ee.complete===!1)console.warn("THREE.WebGLRenderer: Texture marked for update but image is incomplete");else{ue(N,E,S);return}}t.bindTexture(i.TEXTURE_2D,N.__webglTexture,i.TEXTURE0+S)}function Y(E,S){let N=n.get(E);if(E.version>0&&N.__version!==E.version){ue(N,E,S);return}t.bindTexture(i.TEXTURE_2D_ARRAY,N.__webglTexture,i.TEXTURE0+S)}function X(E,S){let N=n.get(E);if(E.version>0&&N.__version!==E.version){ue(N,E,S);return}t.bindTexture(i.TEXTURE_3D,N.__webglTexture,i.TEXTURE0+S)}function q(E,S){let N=n.get(E);if(E.version>0&&N.__version!==E.version){Se(N,E,S);return}t.bindTexture(i.TEXTURE_CUBE_MAP,N.__webglTexture,i.TEXTURE0+S)}let Z={[Ui]:i.REPEAT,[nn]:i.CLAMP_TO_EDGE,[wa]:i.MIRRORED_REPEAT},te={[lt]:i.NEAREST,[Zo]:i.NEAREST_MIPMAP_NEAREST,[Xr]:i.NEAREST_MIPMAP_LINEAR,[gt]:i.LINEAR,[ju]:i.LINEAR_MIPMAP_NEAREST,[Zn]:i.LINEAR_MIPMAP_LINEAR},he={[ah]:i.NEVER,[hh]:i.ALWAYS,[oh]:i.LESS,[Id]:i.LEQUAL,[lh]:i.EQUAL,[uh]:i.GEQUAL,[dh]:i.GREATER,[ch]:i.NOTEQUAL};function z(E,S,N){if(N?(i.texParameteri(E,i.TEXTURE_WRAP_S,Z[S.wrapS]),i.texParameteri(E,i.TEXTURE_WRAP_T,Z[S.wrapT]),(E===i.TEXTURE_3D||E===i.TEXTURE_2D_ARRAY)&&i.texParameteri(E,i.TEXTURE_WRAP_R,Z[S.wrapR]),i.texParameteri(E,i.TEXTURE_MAG_FILTER,te[S.magFilter]),i.texParameteri(E,i.TEXTURE_MIN_FILTER,te[S.minFilter])):(i.texParameteri(E,i.TEXTURE_WRAP_S,i.CLAMP_TO_EDGE),i.texParameteri(E,i.TEXTURE_WRAP_T,i.CLAMP_TO_EDGE),(E===i.TEXTURE_3D||E===i.TEXTURE_2D_ARRAY)&&i.texParameteri(E,i.TEXTURE_WRAP_R,i.CLAMP_TO_EDGE),(S.wrapS!==nn||S.wrapT!==nn)&&console.warn("THREE.WebGLRenderer: Texture is not power of two. Texture.wrapS and Texture.wrapT should be set to THREE.ClampToEdgeWrapping."),i.texParameteri(E,i.TEXTURE_MAG_FILTER,T(S.magFilter)),i.texParameteri(E,i.TEXTURE_MIN_FILTER,T(S.minFilter)),S.minFilter!==lt&&S.minFilter!==gt&&console.warn("THREE.WebGLRenderer: Texture is not power of two. Texture.minFilter should be set to THREE.NearestFilter or THREE.LinearFilter.")),S.compareFunction&&(i.texParameteri(E,i.TEXTURE_COMPARE_MODE,i.COMPARE_REF_TO_TEXTURE),i.texParameteri(E,i.TEXTURE_COMPARE_FUNC,he[S.compareFunction])),e.has("EXT_texture_filter_anisotropic")===!0){let ee=e.get("EXT_texture_filter_anisotropic");if(S.magFilter===lt||S.minFilter!==Xr&&S.minFilter!==Zn||S.type===Ln&&e.has("OES_texture_float_linear")===!1||o===!1&&S.type===ns&&e.has("OES_texture_half_float_linear")===!1)return;(S.anisotropy>1||n.get(S).__currentAnisotropy)&&(i.texParameterf(E,ee.TEXTURE_MAX_ANISOTROPY_EXT,Math.min(S.anisotropy,s.getMaxAnisotropy())),n.get(S).__currentAnisotropy=S.anisotropy)}}function j(E,S){let N=!1;E.__webglInit===void 0&&(E.__webglInit=!0,S.addEventListener("dispose",A));let ee=S.source,J=u.get(ee);J===void 0&&(J={},u.set(ee,J));let Q=P(S);if(Q!==E.__cacheKey){J[Q]===void 0&&(J[Q]={texture:i.createTexture(),usedTimes:0},a.memory.textures++,N=!0),J[Q].usedTimes++;let xe=J[E.__cacheKey];xe!==void 0&&(J[E.__cacheKey].usedTimes--,xe.usedTimes===0&&v(S)),E.__cacheKey=Q,E.__webglTexture=J[Q].texture}return N}function ue(E,S,N){let ee=i.TEXTURE_2D;(S.isDataArrayTexture||S.isCompressedArrayTexture)&&(ee=i.TEXTURE_2D_ARRAY),S.isData3DTexture&&(ee=i.TEXTURE_3D);let J=j(E,S),Q=S.source;t.bindTexture(ee,E.__webglTexture,i.TEXTURE0+N);let xe=n.get(Q);if(Q.version!==xe.__version||J===!0){t.activeTexture(i.TEXTURE0+N);let ce=je.getPrimaries(je.workingColorSpace),fe=S.colorSpace===jt?null:je.getPrimaries(S.colorSpace),Me=S.colorSpace===jt||ce===fe?i.NONE:i.BROWSER_DEFAULT_WEBGL;i.pixelStorei(i.UNPACK_FLIP_Y_WEBGL,S.flipY),i.pixelStorei(i.UNPACK_PREMULTIPLY_ALPHA_WEBGL,S.premultiplyAlpha),i.pixelStorei(i.UNPACK_ALIGNMENT,S.unpackAlignment),i.pixelStorei(i.UNPACK_COLORSPACE_CONVERSION_WEBGL,Me);let Fe=f(S)&&m(S.image)===!1,K=g(S.image,Fe,!1,s.maxTextureSize);K=Ie(S,K);let qe=m(K)||o,w=r.convert(S.format,S.colorSpace),$=r.convert(S.type),oe=M(S.internalFormat,w,$,S.colorSpace,S.isVideoTexture);z(ee,S,qe);let ne,ye=S.mipmaps,ze=o&&S.isVideoTexture!==!0&&oe!==Bd,Xe=xe.__version===void 0||J===!0,ke=B(S,K,qe);if(S.isDepthTexture)oe=i.DEPTH_COMPONENT,o?S.type===Ln?oe=i.DEPTH_COMPONENT32F:S.type===Dn?oe=i.DEPTH_COMPONENT24:S.type===jn?oe=i.DEPTH24_STENCIL8:oe=i.DEPTH_COMPONENT16:S.type===Ln&&console.error("WebGLRenderer: Floating point depth texture requires WebGL2."),S.format===Kn&&oe===i.DEPTH_COMPONENT&&S.type!==oo&&S.type!==Dn&&(console.warn("THREE.WebGLRenderer: Use UnsignedShortType or UnsignedIntType for DepthFormat DepthTexture."),S.type=Dn,$=r.convert(S.type)),S.format===Oi&&oe===i.DEPTH_COMPONENT&&(oe=i.DEPTH_STENCIL,S.type!==jn&&(console.warn("THREE.WebGLRenderer: Use UnsignedInt248Type for DepthStencilFormat DepthTexture."),S.type=jn,$=r.convert(S.type))),Xe&&(ze?t.texStorage2D(i.TEXTURE_2D,1,oe,K.width,K.height):t.texImage2D(i.TEXTURE_2D,0,oe,K.width,K.height,0,w,$,null));else if(S.isDataTexture)if(ye.length>0&&qe){ze&&Xe&&t.texStorage2D(i.TEXTURE_2D,ke,oe,ye[0].width,ye[0].height);for(let ae=0,R=ye.length;ae<R;ae++)ne=ye[ae],ze?t.texSubImage2D(i.TEXTURE_2D,ae,0,0,ne.width,ne.height,w,$,ne.data):t.texImage2D(i.TEXTURE_2D,ae,oe,ne.width,ne.height,0,w,$,ne.data);S.generateMipmaps=!1}else ze?(Xe&&t.texStorage2D(i.TEXTURE_2D,ke,oe,K.width,K.height),t.texSubImage2D(i.TEXTURE_2D,0,0,0,K.width,K.height,w,$,K.data)):t.texImage2D(i.TEXTURE_2D,0,oe,K.width,K.height,0,w,$,K.data);else if(S.isCompressedTexture)if(S.isCompressedArrayTexture){ze&&Xe&&t.texStorage3D(i.TEXTURE_2D_ARRAY,ke,oe,ye[0].width,ye[0].height,K.depth);for(let ae=0,R=ye.length;ae<R;ae++)ne=ye[ae],S.format!==yt?w!==null?ze?t.compressedTexSubImage3D(i.TEXTURE_2D_ARRAY,ae,0,0,0,ne.width,ne.height,K.depth,w,ne.data,0,0):t.compressedTexImage3D(i.TEXTURE_2D_ARRAY,ae,oe,ne.width,ne.height,K.depth,0,ne.data,0,0):console.warn("THREE.WebGLRenderer: Attempt to load unsupported compressed texture format in .uploadTexture()"):ze?t.texSubImage3D(i.TEXTURE_2D_ARRAY,ae,0,0,0,ne.width,ne.height,K.depth,w,$,ne.data):t.texImage3D(i.TEXTURE_2D_ARRAY,ae,oe,ne.width,ne.height,K.depth,0,w,$,ne.data)}else{ze&&Xe&&t.texStorage2D(i.TEXTURE_2D,ke,oe,ye[0].width,ye[0].height);for(let ae=0,R=ye.length;ae<R;ae++)ne=ye[ae],S.format!==yt?w!==null?ze?t.compressedTexSubImage2D(i.TEXTURE_2D,ae,0,0,ne.width,ne.height,w,ne.data):t.compressedTexImage2D(i.TEXTURE_2D,ae,oe,ne.width,ne.height,0,ne.data):console.warn("THREE.WebGLRenderer: Attempt to load unsupported compressed texture format in .uploadTexture()"):ze?t.texSubImage2D(i.TEXTURE_2D,ae,0,0,ne.width,ne.height,w,$,ne.data):t.texImage2D(i.TEXTURE_2D,ae,oe,ne.width,ne.height,0,w,$,ne.data)}else if(S.isDataArrayTexture)ze?(Xe&&t.texStorage3D(i.TEXTURE_2D_ARRAY,ke,oe,K.width,K.height,K.depth),t.texSubImage3D(i.TEXTURE_2D_ARRAY,0,0,0,0,K.width,K.height,K.depth,w,$,K.data)):t.texImage3D(i.TEXTURE_2D_ARRAY,0,oe,K.width,K.height,K.depth,0,w,$,K.data);else if(S.isData3DTexture)ze?(Xe&&t.texStorage3D(i.TEXTURE_3D,ke,oe,K.width,K.height,K.depth),t.texSubImage3D(i.TEXTURE_3D,0,0,0,0,K.width,K.height,K.depth,w,$,K.data)):t.texImage3D(i.TEXTURE_3D,0,oe,K.width,K.height,K.depth,0,w,$,K.data);else if(S.isFramebufferTexture){if(Xe)if(ze)t.texStorage2D(i.TEXTURE_2D,ke,oe,K.width,K.height);else{let ae=K.width,R=K.height;for(let se=0;se<ke;se++)t.texImage2D(i.TEXTURE_2D,se,oe,ae,R,0,w,$,null),ae>>=1,R>>=1}}else if(ye.length>0&&qe){ze&&Xe&&t.texStorage2D(i.TEXTURE_2D,ke,oe,ye[0].width,ye[0].height);for(let ae=0,R=ye.length;ae<R;ae++)ne=ye[ae],ze?t.texSubImage2D(i.TEXTURE_2D,ae,0,0,w,$,ne):t.texImage2D(i.TEXTURE_2D,ae,oe,w,$,ne);S.generateMipmaps=!1}else ze?(Xe&&t.texStorage2D(i.TEXTURE_2D,ke,oe,K.width,K.height),t.texSubImage2D(i.TEXTURE_2D,0,0,0,w,$,K)):t.texImage2D(i.TEXTURE_2D,0,oe,w,$,K);_(S,qe)&&y(ee),xe.__version=Q.version,S.onUpdate&&S.onUpdate(S)}E.__version=S.version}function Se(E,S,N){if(S.image.length!==6)return;let ee=j(E,S),J=S.source;t.bindTexture(i.TEXTURE_CUBE_MAP,E.__webglTexture,i.TEXTURE0+N);let Q=n.get(J);if(J.version!==Q.__version||ee===!0){t.activeTexture(i.TEXTURE0+N);let xe=je.getPrimaries(je.workingColorSpace),ce=S.colorSpace===jt?null:je.getPrimaries(S.colorSpace),fe=S.colorSpace===jt||xe===ce?i.NONE:i.BROWSER_DEFAULT_WEBGL;i.pixelStorei(i.UNPACK_FLIP_Y_WEBGL,S.flipY),i.pixelStorei(i.UNPACK_PREMULTIPLY_ALPHA_WEBGL,S.premultiplyAlpha),i.pixelStorei(i.UNPACK_ALIGNMENT,S.unpackAlignment),i.pixelStorei(i.UNPACK_COLORSPACE_CONVERSION_WEBGL,fe);let Me=S.isCompressedTexture||S.image[0].isCompressedTexture,Fe=S.image[0]&&S.image[0].isDataTexture,K=[];for(let ae=0;ae<6;ae++)!Me&&!Fe?K[ae]=g(S.image[ae],!1,!0,s.maxCubemapSize):K[ae]=Fe?S.image[ae].image:S.image[ae],K[ae]=Ie(S,K[ae]);let qe=K[0],w=m(qe)||o,$=r.convert(S.format,S.colorSpace),oe=r.convert(S.type),ne=M(S.internalFormat,$,oe,S.colorSpace),ye=o&&S.isVideoTexture!==!0,ze=Q.__version===void 0||ee===!0,Xe=B(S,qe,w);z(i.TEXTURE_CUBE_MAP,S,w);let ke;if(Me){ye&&ze&&t.texStorage2D(i.TEXTURE_CUBE_MAP,Xe,ne,qe.width,qe.height);for(let ae=0;ae<6;ae++){ke=K[ae].mipmaps;for(let R=0;R<ke.length;R++){let se=ke[R];S.format!==yt?$!==null?ye?t.compressedTexSubImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+ae,R,0,0,se.width,se.height,$,se.data):t.compressedTexImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+ae,R,ne,se.width,se.height,0,se.data):console.warn("THREE.WebGLRenderer: Attempt to load unsupported compressed texture format in .setTextureCube()"):ye?t.texSubImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+ae,R,0,0,se.width,se.height,$,oe,se.data):t.texImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+ae,R,ne,se.width,se.height,0,$,oe,se.data)}}}else{ke=S.mipmaps,ye&&ze&&(ke.length>0&&Xe++,t.texStorage2D(i.TEXTURE_CUBE_MAP,Xe,ne,K[0].width,K[0].height));for(let ae=0;ae<6;ae++)if(Fe){ye?t.texSubImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+ae,0,0,0,K[ae].width,K[ae].height,$,oe,K[ae].data):t.texImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+ae,0,ne,K[ae].width,K[ae].height,0,$,oe,K[ae].data);for(let R=0;R<ke.length;R++){let re=ke[R].image[ae].image;ye?t.texSubImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+ae,R+1,0,0,re.width,re.height,$,oe,re.data):t.texImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+ae,R+1,ne,re.width,re.height,0,$,oe,re.data)}}else{ye?t.texSubImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+ae,0,0,0,$,oe,K[ae]):t.texImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+ae,0,ne,$,oe,K[ae]);for(let R=0;R<ke.length;R++){let se=ke[R];ye?t.texSubImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+ae,R+1,0,0,$,oe,se.image[ae]):t.texImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+ae,R+1,ne,$,oe,se.image[ae])}}}_(S,w)&&y(i.TEXTURE_CUBE_MAP),Q.__version=J.version,S.onUpdate&&S.onUpdate(S)}E.__version=S.version}function ge(E,S,N,ee,J,Q){let xe=r.convert(N.format,N.colorSpace),ce=r.convert(N.type),fe=M(N.internalFormat,xe,ce,N.colorSpace);if(!n.get(S).__hasExternalTextures){let Fe=Math.max(1,S.width>>Q),K=Math.max(1,S.height>>Q);J===i.TEXTURE_3D||J===i.TEXTURE_2D_ARRAY?t.texImage3D(J,Q,fe,Fe,K,S.depth,0,xe,ce,null):t.texImage2D(J,Q,fe,Fe,K,0,xe,ce,null)}t.bindFramebuffer(i.FRAMEBUFFER,E),me(S)?l.framebufferTexture2DMultisampleEXT(i.FRAMEBUFFER,ee,J,n.get(N).__webglTexture,0,Te(S)):(J===i.TEXTURE_2D||J>=i.TEXTURE_CUBE_MAP_POSITIVE_X&&J<=i.TEXTURE_CUBE_MAP_NEGATIVE_Z)&&i.framebufferTexture2D(i.FRAMEBUFFER,ee,J,n.get(N).__webglTexture,Q),t.bindFramebuffer(i.FRAMEBUFFER,null)}function De(E,S,N){if(i.bindRenderbuffer(i.RENDERBUFFER,E),S.depthBuffer&&!S.stencilBuffer){let ee=o===!0?i.DEPTH_COMPONENT24:i.DEPTH_COMPONENT16;if(N||me(S)){let J=S.depthTexture;J&&J.isDepthTexture&&(J.type===Ln?ee=i.DEPTH_COMPONENT32F:J.type===Dn&&(ee=i.DEPTH_COMPONENT24));let Q=Te(S);me(S)?l.renderbufferStorageMultisampleEXT(i.RENDERBUFFER,Q,ee,S.width,S.height):i.renderbufferStorageMultisample(i.RENDERBUFFER,Q,ee,S.width,S.height)}else i.renderbufferStorage(i.RENDERBUFFER,ee,S.width,S.height);i.framebufferRenderbuffer(i.FRAMEBUFFER,i.DEPTH_ATTACHMENT,i.RENDERBUFFER,E)}else if(S.depthBuffer&&S.stencilBuffer){let ee=Te(S);N&&me(S)===!1?i.renderbufferStorageMultisample(i.RENDERBUFFER,ee,i.DEPTH24_STENCIL8,S.width,S.height):me(S)?l.renderbufferStorageMultisampleEXT(i.RENDERBUFFER,ee,i.DEPTH24_STENCIL8,S.width,S.height):i.renderbufferStorage(i.RENDERBUFFER,i.DEPTH_STENCIL,S.width,S.height),i.framebufferRenderbuffer(i.FRAMEBUFFER,i.DEPTH_STENCIL_ATTACHMENT,i.RENDERBUFFER,E)}else{let ee=S.isWebGLMultipleRenderTargets===!0?S.texture:[S.texture];for(let J=0;J<ee.length;J++){let Q=ee[J],xe=r.convert(Q.format,Q.colorSpace),ce=r.convert(Q.type),fe=M(Q.internalFormat,xe,ce,Q.colorSpace),Me=Te(S);N&&me(S)===!1?i.renderbufferStorageMultisample(i.RENDERBUFFER,Me,fe,S.width,S.height):me(S)?l.renderbufferStorageMultisampleEXT(i.RENDERBUFFER,Me,fe,S.width,S.height):i.renderbufferStorage(i.RENDERBUFFER,fe,S.width,S.height)}}i.bindRenderbuffer(i.RENDERBUFFER,null)}function Le(E,S){if(S&&S.isWebGLCubeRenderTarget)throw new Error("Depth Texture with cube render targets is not supported");if(t.bindFramebuffer(i.FRAMEBUFFER,E),!(S.depthTexture&&S.depthTexture.isDepthTexture))throw new Error("renderTarget.depthTexture must be an instance of THREE.DepthTexture");(!n.get(S.depthTexture).__webglTexture||S.depthTexture.image.width!==S.width||S.depthTexture.image.height!==S.height)&&(S.depthTexture.image.width=S.width,S.depthTexture.image.height=S.height,S.depthTexture.needsUpdate=!0),V(S.depthTexture,0);let ee=n.get(S.depthTexture).__webglTexture,J=Te(S);if(S.depthTexture.format===Kn)me(S)?l.framebufferTexture2DMultisampleEXT(i.FRAMEBUFFER,i.DEPTH_ATTACHMENT,i.TEXTURE_2D,ee,0,J):i.framebufferTexture2D(i.FRAMEBUFFER,i.DEPTH_ATTACHMENT,i.TEXTURE_2D,ee,0);else if(S.depthTexture.format===Oi)me(S)?l.framebufferTexture2DMultisampleEXT(i.FRAMEBUFFER,i.DEPTH_STENCIL_ATTACHMENT,i.TEXTURE_2D,ee,0,J):i.framebufferTexture2D(i.FRAMEBUFFER,i.DEPTH_STENCIL_ATTACHMENT,i.TEXTURE_2D,ee,0);else throw new Error("Unknown depthTexture format")}function _e(E){let S=n.get(E),N=E.isWebGLCubeRenderTarget===!0;if(E.depthTexture&&!S.__autoAllocateDepthBuffer){if(N)throw new Error("target.depthTexture not supported in Cube render targets");Le(S.__webglFramebuffer,E)}else if(N){S.__webglDepthbuffer=[];for(let ee=0;ee<6;ee++)t.bindFramebuffer(i.FRAMEBUFFER,S.__webglFramebuffer[ee]),S.__webglDepthbuffer[ee]=i.createRenderbuffer(),De(S.__webglDepthbuffer[ee],E,!1)}else t.bindFramebuffer(i.FRAMEBUFFER,S.__webglFramebuffer),S.__webglDepthbuffer=i.createRenderbuffer(),De(S.__webglDepthbuffer,E,!1);t.bindFramebuffer(i.FRAMEBUFFER,null)}function We(E,S,N){let ee=n.get(E);S!==void 0&&ge(ee.__webglFramebuffer,E,E.texture,i.COLOR_ATTACHMENT0,i.TEXTURE_2D,0),N!==void 0&&_e(E)}function F(E){let S=E.texture,N=n.get(E),ee=n.get(S);E.addEventListener("dispose",H),E.isWebGLMultipleRenderTargets!==!0&&(ee.__webglTexture===void 0&&(ee.__webglTexture=i.createTexture()),ee.__version=S.version,a.memory.textures++);let J=E.isWebGLCubeRenderTarget===!0,Q=E.isWebGLMultipleRenderTargets===!0,xe=m(E)||o;if(J){N.__webglFramebuffer=[];for(let ce=0;ce<6;ce++)if(o&&S.mipmaps&&S.mipmaps.length>0){N.__webglFramebuffer[ce]=[];for(let fe=0;fe<S.mipmaps.length;fe++)N.__webglFramebuffer[ce][fe]=i.createFramebuffer()}else N.__webglFramebuffer[ce]=i.createFramebuffer()}else{if(o&&S.mipmaps&&S.mipmaps.length>0){N.__webglFramebuffer=[];for(let ce=0;ce<S.mipmaps.length;ce++)N.__webglFramebuffer[ce]=i.createFramebuffer()}else N.__webglFramebuffer=i.createFramebuffer();if(Q)if(s.drawBuffers){let ce=E.texture;for(let fe=0,Me=ce.length;fe<Me;fe++){let Fe=n.get(ce[fe]);Fe.__webglTexture===void 0&&(Fe.__webglTexture=i.createTexture(),a.memory.textures++)}}else console.warn("THREE.WebGLRenderer: WebGLMultipleRenderTargets can only be used with WebGL2 or WEBGL_draw_buffers extension.");if(o&&E.samples>0&&me(E)===!1){let ce=Q?S:[S];N.__webglMultisampledFramebuffer=i.createFramebuffer(),N.__webglColorRenderbuffer=[],t.bindFramebuffer(i.FRAMEBUFFER,N.__webglMultisampledFramebuffer);for(let fe=0;fe<ce.length;fe++){let Me=ce[fe];N.__webglColorRenderbuffer[fe]=i.createRenderbuffer(),i.bindRenderbuffer(i.RENDERBUFFER,N.__webglColorRenderbuffer[fe]);let Fe=r.convert(Me.format,Me.colorSpace),K=r.convert(Me.type),qe=M(Me.internalFormat,Fe,K,Me.colorSpace,E.isXRRenderTarget===!0),w=Te(E);i.renderbufferStorageMultisample(i.RENDERBUFFER,w,qe,E.width,E.height),i.framebufferRenderbuffer(i.FRAMEBUFFER,i.COLOR_ATTACHMENT0+fe,i.RENDERBUFFER,N.__webglColorRenderbuffer[fe])}i.bindRenderbuffer(i.RENDERBUFFER,null),E.depthBuffer&&(N.__webglDepthRenderbuffer=i.createRenderbuffer(),De(N.__webglDepthRenderbuffer,E,!0)),t.bindFramebuffer(i.FRAMEBUFFER,null)}}if(J){t.bindTexture(i.TEXTURE_CUBE_MAP,ee.__webglTexture),z(i.TEXTURE_CUBE_MAP,S,xe);for(let ce=0;ce<6;ce++)if(o&&S.mipmaps&&S.mipmaps.length>0)for(let fe=0;fe<S.mipmaps.length;fe++)ge(N.__webglFramebuffer[ce][fe],E,S,i.COLOR_ATTACHMENT0,i.TEXTURE_CUBE_MAP_POSITIVE_X+ce,fe);else ge(N.__webglFramebuffer[ce],E,S,i.COLOR_ATTACHMENT0,i.TEXTURE_CUBE_MAP_POSITIVE_X+ce,0);_(S,xe)&&y(i.TEXTURE_CUBE_MAP),t.unbindTexture()}else if(Q){let ce=E.texture;for(let fe=0,Me=ce.length;fe<Me;fe++){let Fe=ce[fe],K=n.get(Fe);t.bindTexture(i.TEXTURE_2D,K.__webglTexture),z(i.TEXTURE_2D,Fe,xe),ge(N.__webglFramebuffer,E,Fe,i.COLOR_ATTACHMENT0+fe,i.TEXTURE_2D,0),_(Fe,xe)&&y(i.TEXTURE_2D)}t.unbindTexture()}else{let ce=i.TEXTURE_2D;if((E.isWebGL3DRenderTarget||E.isWebGLArrayRenderTarget)&&(o?ce=E.isWebGL3DRenderTarget?i.TEXTURE_3D:i.TEXTURE_2D_ARRAY:console.error("THREE.WebGLTextures: THREE.Data3DTexture and THREE.DataArrayTexture only supported with WebGL2.")),t.bindTexture(ce,ee.__webglTexture),z(ce,S,xe),o&&S.mipmaps&&S.mipmaps.length>0)for(let fe=0;fe<S.mipmaps.length;fe++)ge(N.__webglFramebuffer[fe],E,S,i.COLOR_ATTACHMENT0,ce,fe);else ge(N.__webglFramebuffer,E,S,i.COLOR_ATTACHMENT0,ce,0);_(S,xe)&&y(ce),t.unbindTexture()}E.depthBuffer&&_e(E)}function pt(E){let S=m(E)||o,N=E.isWebGLMultipleRenderTargets===!0?E.texture:[E.texture];for(let ee=0,J=N.length;ee<J;ee++){let Q=N[ee];if(_(Q,S)){let xe=E.isWebGLCubeRenderTarget?i.TEXTURE_CUBE_MAP:i.TEXTURE_2D,ce=n.get(Q).__webglTexture;t.bindTexture(xe,ce),y(xe),t.unbindTexture()}}}function Ee(E){if(o&&E.samples>0&&me(E)===!1){let S=E.isWebGLMultipleRenderTargets?E.texture:[E.texture],N=E.width,ee=E.height,J=i.COLOR_BUFFER_BIT,Q=[],xe=E.stencilBuffer?i.DEPTH_STENCIL_ATTACHMENT:i.DEPTH_ATTACHMENT,ce=n.get(E),fe=E.isWebGLMultipleRenderTargets===!0;if(fe)for(let Me=0;Me<S.length;Me++)t.bindFramebuffer(i.FRAMEBUFFER,ce.__webglMultisampledFramebuffer),i.framebufferRenderbuffer(i.FRAMEBUFFER,i.COLOR_ATTACHMENT0+Me,i.RENDERBUFFER,null),t.bindFramebuffer(i.FRAMEBUFFER,ce.__webglFramebuffer),i.framebufferTexture2D(i.DRAW_FRAMEBUFFER,i.COLOR_ATTACHMENT0+Me,i.TEXTURE_2D,null,0);t.bindFramebuffer(i.READ_FRAMEBUFFER,ce.__webglMultisampledFramebuffer),t.bindFramebuffer(i.DRAW_FRAMEBUFFER,ce.__webglFramebuffer);for(let Me=0;Me<S.length;Me++){Q.push(i.COLOR_ATTACHMENT0+Me),E.depthBuffer&&Q.push(xe);let Fe=ce.__ignoreDepthValues!==void 0?ce.__ignoreDepthValues:!1;if(Fe===!1&&(E.depthBuffer&&(J|=i.DEPTH_BUFFER_BIT),E.stencilBuffer&&(J|=i.STENCIL_BUFFER_BIT)),fe&&i.framebufferRenderbuffer(i.READ_FRAMEBUFFER,i.COLOR_ATTACHMENT0,i.RENDERBUFFER,ce.__webglColorRenderbuffer[Me]),Fe===!0&&(i.invalidateFramebuffer(i.READ_FRAMEBUFFER,[xe]),i.invalidateFramebuffer(i.DRAW_FRAMEBUFFER,[xe])),fe){let K=n.get(S[Me]).__webglTexture;i.framebufferTexture2D(i.DRAW_FRAMEBUFFER,i.COLOR_ATTACHMENT0,i.TEXTURE_2D,K,0)}i.blitFramebuffer(0,0,N,ee,0,0,N,ee,J,i.NEAREST),d&&i.invalidateFramebuffer(i.READ_FRAMEBUFFER,Q)}if(t.bindFramebuffer(i.READ_FRAMEBUFFER,null),t.bindFramebuffer(i.DRAW_FRAMEBUFFER,null),fe)for(let Me=0;Me<S.length;Me++){t.bindFramebuffer(i.FRAMEBUFFER,ce.__webglMultisampledFramebuffer),i.framebufferRenderbuffer(i.FRAMEBUFFER,i.COLOR_ATTACHMENT0+Me,i.RENDERBUFFER,ce.__webglColorRenderbuffer[Me]);let Fe=n.get(S[Me]).__webglTexture;t.bindFramebuffer(i.FRAMEBUFFER,ce.__webglFramebuffer),i.framebufferTexture2D(i.DRAW_FRAMEBUFFER,i.COLOR_ATTACHMENT0+Me,i.TEXTURE_2D,Fe,0)}t.bindFramebuffer(i.DRAW_FRAMEBUFFER,ce.__webglMultisampledFramebuffer)}}function Te(E){return Math.min(s.maxSamples,E.samples)}function me(E){let S=n.get(E);return o&&E.samples>0&&e.has("WEBGL_multisampled_render_to_texture")===!0&&S.__useRenderToTexture!==!1}function Qe(E){let S=a.render.frame;c.get(E)!==S&&(c.set(E,S),E.update())}function Ie(E,S){let N=E.colorSpace,ee=E.format,J=E.type;return E.isCompressedTexture===!0||E.isVideoTexture===!0||E.format===Ta||N!==sn&&N!==jt&&(je.getTransfer(N)===et?o===!1?e.has("EXT_sRGB")===!0&&ee===yt?(E.format=Ta,E.minFilter=gt,E.generateMipmaps=!1):S=sr.sRGBToLinear(S):(ee!==yt||J!==Kt)&&console.warn("THREE.WebGLTextures: sRGB encoded textures have to use RGBAFormat and UnsignedByteType."):console.error("THREE.WebGLTextures: Unsupported texture color space:",N)),S}this.allocateTextureUnit=D,this.resetTextureUnits=ie,this.setTexture2D=V,this.setTexture2DArray=Y,this.setTexture3D=X,this.setTextureCube=q,this.rebindTextures=We,this.setupRenderTarget=F,this.updateRenderTargetMipmap=pt,this.updateMultisampleRenderTarget=Ee,this.setupDepthRenderbuffer=_e,this.setupFrameBufferTexture=ge,this.useMultisampledRTT=me}function x0(i,e,t){let n=t.isWebGL2;function s(r,a=jt){let o,l=je.getTransfer(a);if(r===Kt)return i.UNSIGNED_BYTE;if(r===Md)return i.UNSIGNED_SHORT_4_4_4_4;if(r===Ad)return i.UNSIGNED_SHORT_5_5_5_1;if(r===Ku)return i.BYTE;if(r===Ju)return i.SHORT;if(r===oo)return i.UNSIGNED_SHORT;if(r===_d)return i.INT;if(r===Dn)return i.UNSIGNED_INT;if(r===Ln)return i.FLOAT;if(r===ns)return n?i.HALF_FLOAT:(o=e.get("OES_texture_half_float"),o!==null?o.HALF_FLOAT_OES:null);if(r===Zu)return i.ALPHA;if(r===yt)return i.RGBA;if(r===Qu)return i.LUMINANCE;if(r===eh)return i.LUMINANCE_ALPHA;if(r===Kn)return i.DEPTH_COMPONENT;if(r===Oi)return i.DEPTH_STENCIL;if(r===Ta)return o=e.get("EXT_sRGB"),o!==null?o.SRGB_ALPHA_EXT:null;if(r===lo)return i.RED;if(r===wd)return i.RED_INTEGER;if(r===th)return i.RG;if(r===Td)return i.RG_INTEGER;if(r===Rd)return i.RGBA_INTEGER;if(r===Yr||r===$r||r===jr||r===Kr)if(l===et)if(o=e.get("WEBGL_compressed_texture_s3tc_srgb"),o!==null){if(r===Yr)return o.COMPRESSED_SRGB_S3TC_DXT1_EXT;if(r===$r)return o.COMPRESSED_SRGB_ALPHA_S3TC_DXT1_EXT;if(r===jr)return o.COMPRESSED_SRGB_ALPHA_S3TC_DXT3_EXT;if(r===Kr)return o.COMPRESSED_SRGB_ALPHA_S3TC_DXT5_EXT}else return null;else if(o=e.get("WEBGL_compressed_texture_s3tc"),o!==null){if(r===Yr)return o.COMPRESSED_RGB_S3TC_DXT1_EXT;if(r===$r)return o.COMPRESSED_RGBA_S3TC_DXT1_EXT;if(r===jr)return o.COMPRESSED_RGBA_S3TC_DXT3_EXT;if(r===Kr)return o.COMPRESSED_RGBA_S3TC_DXT5_EXT}else return null;if(r===Qo||r===el||r===tl||r===nl)if(o=e.get("WEBGL_compressed_texture_pvrtc"),o!==null){if(r===Qo)return o.COMPRESSED_RGB_PVRTC_4BPPV1_IMG;if(r===el)return o.COMPRESSED_RGB_PVRTC_2BPPV1_IMG;if(r===tl)return o.COMPRESSED_RGBA_PVRTC_4BPPV1_IMG;if(r===nl)return o.COMPRESSED_RGBA_PVRTC_2BPPV1_IMG}else return null;if(r===Bd)return o=e.get("WEBGL_compressed_texture_etc1"),o!==null?o.COMPRESSED_RGB_ETC1_WEBGL:null;if(r===il||r===sl)if(o=e.get("WEBGL_compressed_texture_etc"),o!==null){if(r===il)return l===et?o.COMPRESSED_SRGB8_ETC2:o.COMPRESSED_RGB8_ETC2;if(r===sl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ETC2_EAC:o.COMPRESSED_RGBA8_ETC2_EAC}else return null;if(r===rl||r===al||r===ol||r===ll||r===dl||r===cl||r===ul||r===hl||r===pl||r===fl||r===ml||r===xl||r===gl||r===yl)if(o=e.get("WEBGL_compressed_texture_astc"),o!==null){if(r===rl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_4x4_KHR:o.COMPRESSED_RGBA_ASTC_4x4_KHR;if(r===al)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_5x4_KHR:o.COMPRESSED_RGBA_ASTC_5x4_KHR;if(r===ol)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_5x5_KHR:o.COMPRESSED_RGBA_ASTC_5x5_KHR;if(r===ll)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_6x5_KHR:o.COMPRESSED_RGBA_ASTC_6x5_KHR;if(r===dl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_6x6_KHR:o.COMPRESSED_RGBA_ASTC_6x6_KHR;if(r===cl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_8x5_KHR:o.COMPRESSED_RGBA_ASTC_8x5_KHR;if(r===ul)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_8x6_KHR:o.COMPRESSED_RGBA_ASTC_8x6_KHR;if(r===hl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_8x8_KHR:o.COMPRESSED_RGBA_ASTC_8x8_KHR;if(r===pl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_10x5_KHR:o.COMPRESSED_RGBA_ASTC_10x5_KHR;if(r===fl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_10x6_KHR:o.COMPRESSED_RGBA_ASTC_10x6_KHR;if(r===ml)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_10x8_KHR:o.COMPRESSED_RGBA_ASTC_10x8_KHR;if(r===xl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_10x10_KHR:o.COMPRESSED_RGBA_ASTC_10x10_KHR;if(r===gl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_12x10_KHR:o.COMPRESSED_RGBA_ASTC_12x10_KHR;if(r===yl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_12x12_KHR:o.COMPRESSED_RGBA_ASTC_12x12_KHR}else return null;if(r===Jr||r===Sl||r===bl)if(o=e.get("EXT_texture_compression_bptc"),o!==null){if(r===Jr)return l===et?o.COMPRESSED_SRGB_ALPHA_BPTC_UNORM_EXT:o.COMPRESSED_RGBA_BPTC_UNORM_EXT;if(r===Sl)return o.COMPRESSED_RGB_BPTC_SIGNED_FLOAT_EXT;if(r===bl)return o.COMPRESSED_RGB_BPTC_UNSIGNED_FLOAT_EXT}else return null;if(r===nh||r===Cl||r===El||r===vl)if(o=e.get("EXT_texture_compression_rgtc"),o!==null){if(r===Jr)return o.COMPRESSED_RED_RGTC1_EXT;if(r===Cl)return o.COMPRESSED_SIGNED_RED_RGTC1_EXT;if(r===El)return o.COMPRESSED_RED_GREEN_RGTC2_EXT;if(r===vl)return o.COMPRESSED_SIGNED_RED_GREEN_RGTC2_EXT}else return null;return r===jn?n?i.UNSIGNED_INT_24_8:(o=e.get("WEBGL_depth_texture"),o!==null?o.UNSIGNED_INT_24_8_WEBGL:null):i[r]!==void 0?i[r]:null}return{convert:s}}var za=class extends Lt{constructor(e=[]){super(),this.isArrayCamera=!0,this.cameras=e}},Ot=class extends Pt{constructor(){super(),this.isGroup=!0,this.type="Group"}},g0={type:"move"},ts=class{constructor(){this._targetRay=null,this._grip=null,this._hand=null}getHandSpace(){return this._hand===null&&(this._hand=new Ot,this._hand.matrixAutoUpdate=!1,this._hand.visible=!1,this._hand.joints={},this._hand.inputState={pinching:!1}),this._hand}getTargetRaySpace(){return this._targetRay===null&&(this._targetRay=new Ot,this._targetRay.matrixAutoUpdate=!1,this._targetRay.visible=!1,this._targetRay.hasLinearVelocity=!1,this._targetRay.linearVelocity=new L,this._targetRay.hasAngularVelocity=!1,this._targetRay.angularVelocity=new L),this._targetRay}getGripSpace(){return this._grip===null&&(this._grip=new Ot,this._grip.matrixAutoUpdate=!1,this._grip.visible=!1,this._grip.hasLinearVelocity=!1,this._grip.linearVelocity=new L,this._grip.hasAngularVelocity=!1,this._grip.angularVelocity=new L),this._grip}dispatchEvent(e){return this._targetRay!==null&&this._targetRay.dispatchEvent(e),this._grip!==null&&this._grip.dispatchEvent(e),this._hand!==null&&this._hand.dispatchEvent(e),this}connect(e){if(e&&e.hand){let t=this._hand;if(t)for(let n of e.hand.values())this._getHandJoint(t,n)}return this.dispatchEvent({type:"connected",data:e}),this}disconnect(e){return this.dispatchEvent({type:"disconnected",data:e}),this._targetRay!==null&&(this._targetRay.visible=!1),this._grip!==null&&(this._grip.visible=!1),this._hand!==null&&(this._hand.visible=!1),this}update(e,t,n){let s=null,r=null,a=null,o=this._targetRay,l=this._grip,d=this._hand;if(e&&t.session.visibilityState!=="visible-blurred"){if(d&&e.hand){a=!0;for(let g of e.hand.values()){let m=t.getJointPose(g,n),f=this._getHandJoint(d,g);m!==null&&(f.matrix.fromArray(m.transform.matrix),f.matrix.decompose(f.position,f.rotation,f.scale),f.matrixWorldNeedsUpdate=!0,f.jointRadius=m.radius),f.visible=m!==null}let c=d.joints["index-finger-tip"],h=d.joints["thumb-tip"],u=c.position.distanceTo(h.position),p=.02,x=.005;d.inputState.pinching&&u>p+x?(d.inputState.pinching=!1,this.dispatchEvent({type:"pinchend",handedness:e.handedness,target:this})):!d.inputState.pinching&&u<=p-x&&(d.inputState.pinching=!0,this.dispatchEvent({type:"pinchstart",handedness:e.handedness,target:this}))}else l!==null&&e.gripSpace&&(r=t.getPose(e.gripSpace,n),r!==null&&(l.matrix.fromArray(r.transform.matrix),l.matrix.decompose(l.position,l.rotation,l.scale),l.matrixWorldNeedsUpdate=!0,r.linearVelocity?(l.hasLinearVelocity=!0,l.linearVelocity.copy(r.linearVelocity)):l.hasLinearVelocity=!1,r.angularVelocity?(l.hasAngularVelocity=!0,l.angularVelocity.copy(r.angularVelocity)):l.hasAngularVelocity=!1));o!==null&&(s=t.getPose(e.targetRaySpace,n),s===null&&r!==null&&(s=r),s!==null&&(o.matrix.fromArray(s.transform.matrix),o.matrix.decompose(o.position,o.rotation,o.scale),o.matrixWorldNeedsUpdate=!0,s.linearVelocity?(o.hasLinearVelocity=!0,o.linearVelocity.copy(s.linearVelocity)):o.hasLinearVelocity=!1,s.angularVelocity?(o.hasAngularVelocity=!0,o.angularVelocity.copy(s.angularVelocity)):o.hasAngularVelocity=!1,this.dispatchEvent(g0)))}return o!==null&&(o.visible=s!==null),l!==null&&(l.visible=r!==null),d!==null&&(d.visible=a!==null),this}_getHandJoint(e,t){if(e.joints[t.jointName]===void 0){let n=new Ot;n.matrixAutoUpdate=!1,n.visible=!1,e.joints[t.jointName]=n,e.add(n)}return e.joints[t.jointName]}},Va=class extends un{constructor(e,t){super();let n=this,s=null,r=1,a=null,o="local-floor",l=1,d=null,c=null,h=null,u=null,p=null,x=null,g=t.getContextAttributes(),m=null,f=null,_=[],y=[],M=new we,B=null,T=new Lt;T.layers.enable(1),T.viewport=new St;let A=new Lt;A.layers.enable(2),A.viewport=new St;let H=[T,A],b=new za;b.layers.enable(1),b.layers.enable(2);let v=null,k=null;this.cameraAutoUpdate=!0,this.enabled=!1,this.isPresenting=!1,this.getController=function(z){let j=_[z];return j===void 0&&(j=new ts,_[z]=j),j.getTargetRaySpace()},this.getControllerGrip=function(z){let j=_[z];return j===void 0&&(j=new ts,_[z]=j),j.getGripSpace()},this.getHand=function(z){let j=_[z];return j===void 0&&(j=new ts,_[z]=j),j.getHandSpace()};function W(z){let j=y.indexOf(z.inputSource);if(j===-1)return;let ue=_[j];ue!==void 0&&(ue.update(z.inputSource,z.frame,d||a),ue.dispatchEvent({type:z.type,data:z.inputSource}))}function ie(){s.removeEventListener("select",W),s.removeEventListener("selectstart",W),s.removeEventListener("selectend",W),s.removeEventListener("squeeze",W),s.removeEventListener("squeezestart",W),s.removeEventListener("squeezeend",W),s.removeEventListener("end",ie),s.removeEventListener("inputsourceschange",D);for(let z=0;z<_.length;z++){let j=y[z];j!==null&&(y[z]=null,_[z].disconnect(j))}v=null,k=null,e.setRenderTarget(m),p=null,u=null,h=null,s=null,f=null,he.stop(),n.isPresenting=!1,e.setPixelRatio(B),e.setSize(M.width,M.height,!1),n.dispatchEvent({type:"sessionend"})}this.setFramebufferScaleFactor=function(z){r=z,n.isPresenting===!0&&console.warn("THREE.WebXRManager: Cannot change framebuffer scale while presenting.")},this.setReferenceSpaceType=function(z){o=z,n.isPresenting===!0&&console.warn("THREE.WebXRManager: Cannot change reference space type while presenting.")},this.getReferenceSpace=function(){return d||a},this.setReferenceSpace=function(z){d=z},this.getBaseLayer=function(){return u!==null?u:p},this.getBinding=function(){return h},this.getFrame=function(){return x},this.getSession=function(){return s},this.setSession=async function(z){if(s=z,s!==null){if(m=e.getRenderTarget(),s.addEventListener("select",W),s.addEventListener("selectstart",W),s.addEventListener("selectend",W),s.addEventListener("squeeze",W),s.addEventListener("squeezestart",W),s.addEventListener("squeezeend",W),s.addEventListener("end",ie),s.addEventListener("inputsourceschange",D),g.xrCompatible!==!0&&await t.makeXRCompatible(),B=e.getPixelRatio(),e.getSize(M),s.renderState.layers===void 0||e.capabilities.isWebGL2===!1){let j={antialias:s.renderState.layers===void 0?g.antialias:!0,alpha:!0,depth:g.depth,stencil:g.stencil,framebufferScaleFactor:r};p=new XRWebGLLayer(s,t,j),s.updateRenderState({baseLayer:p}),e.setPixelRatio(1),e.setSize(p.framebufferWidth,p.framebufferHeight,!1),f=new rn(p.framebufferWidth,p.framebufferHeight,{format:yt,type:Kt,colorSpace:e.outputColorSpace,stencilBuffer:g.stencil})}else{let j=null,ue=null,Se=null;g.depth&&(Se=g.stencil?t.DEPTH24_STENCIL8:t.DEPTH_COMPONENT24,j=g.stencil?Oi:Kn,ue=g.stencil?jn:Dn);let ge={colorFormat:t.RGBA8,depthFormat:Se,scaleFactor:r};h=new XRWebGLBinding(s,t),u=h.createProjectionLayer(ge),s.updateRenderState({layers:[u]}),e.setPixelRatio(1),e.setSize(u.textureWidth,u.textureHeight,!1),f=new rn(u.textureWidth,u.textureHeight,{format:yt,type:Kt,depthTexture:new ur(u.textureWidth,u.textureHeight,ue,void 0,void 0,void 0,void 0,void 0,void 0,j),stencilBuffer:g.stencil,colorSpace:e.outputColorSpace,samples:g.antialias?4:0});let De=e.properties.get(f);De.__ignoreDepthValues=u.ignoreDepthValues}f.isXRRenderTarget=!0,this.setFoveation(l),d=null,a=await s.requestReferenceSpace(o),he.setContext(s),he.start(),n.isPresenting=!0,n.dispatchEvent({type:"sessionstart"})}},this.getEnvironmentBlendMode=function(){if(s!==null)return s.environmentBlendMode};function D(z){for(let j=0;j<z.removed.length;j++){let ue=z.removed[j],Se=y.indexOf(ue);Se>=0&&(y[Se]=null,_[Se].disconnect(ue))}for(let j=0;j<z.added.length;j++){let ue=z.added[j],Se=y.indexOf(ue);if(Se===-1){for(let De=0;De<_.length;De++)if(De>=y.length){y.push(ue),Se=De;break}else if(y[De]===null){y[De]=ue,Se=De;break}if(Se===-1)break}let ge=_[Se];ge&&ge.connect(ue)}}let P=new L,V=new L;function Y(z,j,ue){P.setFromMatrixPosition(j.matrixWorld),V.setFromMatrixPosition(ue.matrixWorld);let Se=P.distanceTo(V),ge=j.projectionMatrix.elements,De=ue.projectionMatrix.elements,Le=ge[14]/(ge[10]-1),_e=ge[14]/(ge[10]+1),We=(ge[9]+1)/ge[5],F=(ge[9]-1)/ge[5],pt=(ge[8]-1)/ge[0],Ee=(De[8]+1)/De[0],Te=Le*pt,me=Le*Ee,Qe=Se/(-pt+Ee),Ie=Qe*-pt;j.matrixWorld.decompose(z.position,z.quaternion,z.scale),z.translateX(Ie),z.translateZ(Qe),z.matrixWorld.compose(z.position,z.quaternion,z.scale),z.matrixWorldInverse.copy(z.matrixWorld).invert();let E=Le+Qe,S=_e+Qe,N=Te-Ie,ee=me+(Se-Ie),J=We*_e/S*E,Q=F*_e/S*E;z.projectionMatrix.makePerspective(N,ee,J,Q,E,S),z.projectionMatrixInverse.copy(z.projectionMatrix).invert()}function X(z,j){j===null?z.matrixWorld.copy(z.matrix):z.matrixWorld.multiplyMatrices(j.matrixWorld,z.matrix),z.matrixWorldInverse.copy(z.matrixWorld).invert()}this.updateCamera=function(z){if(s===null)return;b.near=A.near=T.near=z.near,b.far=A.far=T.far=z.far,(v!==b.near||k!==b.far)&&(s.updateRenderState({depthNear:b.near,depthFar:b.far}),v=b.near,k=b.far);let j=z.parent,ue=b.cameras;X(b,j);for(let Se=0;Se<ue.length;Se++)X(ue[Se],j);ue.length===2?Y(b,T,A):b.projectionMatrix.copy(T.projectionMatrix),q(z,b,j)};function q(z,j,ue){ue===null?z.matrix.copy(j.matrixWorld):(z.matrix.copy(ue.matrixWorld),z.matrix.invert(),z.matrix.multiply(j.matrixWorld)),z.matrix.decompose(z.position,z.quaternion,z.scale),z.updateMatrixWorld(!0),z.projectionMatrix.copy(j.projectionMatrix),z.projectionMatrixInverse.copy(j.projectionMatrixInverse),z.isPerspectiveCamera&&(z.fov=is*2*Math.atan(1/z.projectionMatrix.elements[5]),z.zoom=1)}this.getCamera=function(){return b},this.getFoveation=function(){if(!(u===null&&p===null))return l},this.setFoveation=function(z){l=z,u!==null&&(u.fixedFoveation=z),p!==null&&p.fixedFoveation!==void 0&&(p.fixedFoveation=z)};let Z=null;function te(z,j){if(c=j.getViewerPose(d||a),x=j,c!==null){let ue=c.views;p!==null&&(e.setRenderTargetFramebuffer(f,p.framebuffer),e.setRenderTarget(f));let Se=!1;ue.length!==b.cameras.length&&(b.cameras.length=0,Se=!0);for(let ge=0;ge<ue.length;ge++){let De=ue[ge],Le=null;if(p!==null)Le=p.getViewport(De);else{let We=h.getViewSubImage(u,De);Le=We.viewport,ge===0&&(e.setRenderTargetTextures(f,We.colorTexture,u.ignoreDepthValues?void 0:We.depthStencilTexture),e.setRenderTarget(f))}let _e=H[ge];_e===void 0&&(_e=new Lt,_e.layers.enable(ge),_e.viewport=new St,H[ge]=_e),_e.matrix.fromArray(De.transform.matrix),_e.matrix.decompose(_e.position,_e.quaternion,_e.scale),_e.projectionMatrix.fromArray(De.projectionMatrix),_e.projectionMatrixInverse.copy(_e.projectionMatrix).invert(),_e.viewport.set(Le.x,Le.y,Le.width,Le.height),ge===0&&(b.matrix.copy(_e.matrix),b.matrix.decompose(b.position,b.quaternion,b.scale)),Se===!0&&b.cameras.push(_e)}}for(let ue=0;ue<_.length;ue++){let Se=y[ue],ge=_[ue];Se!==null&&ge!==void 0&&ge.update(Se,j,d||a)}Z&&Z(z,j),j.detectedPlanes&&n.dispatchEvent({type:"planesdetected",data:j}),x=null}let he=new Od;he.setAnimationLoop(te),this.setAnimationLoop=function(z){Z=z},this.dispose=function(){}}};function y0(i,e){function t(m,f){m.matrixAutoUpdate===!0&&m.updateMatrix(),f.value.copy(m.matrix)}function n(m,f){f.color.getRGB(m.fogColor.value,Ud(i)),f.isFog?(m.fogNear.value=f.near,m.fogFar.value=f.far):f.isFogExp2&&(m.fogDensity.value=f.density)}function s(m,f,_,y,M){f.isMeshBasicMaterial||f.isMeshLambertMaterial?r(m,f):f.isMeshToonMaterial?(r(m,f),h(m,f)):f.isMeshPhongMaterial?(r(m,f),c(m,f)):f.isMeshStandardMaterial?(r(m,f),u(m,f),f.isMeshPhysicalMaterial&&p(m,f,M)):f.isMeshMatcapMaterial?(r(m,f),x(m,f)):f.isMeshDepthMaterial?r(m,f):f.isMeshDistanceMaterial?(r(m,f),g(m,f)):f.isMeshNormalMaterial?r(m,f):f.isLineBasicMaterial?(a(m,f),f.isLineDashedMaterial&&o(m,f)):f.isPointsMaterial?l(m,f,_,y):f.isSpriteMaterial?d(m,f):f.isShadowMaterial?(m.color.value.copy(f.color),m.opacity.value=f.opacity):f.isShaderMaterial&&(f.uniformsNeedUpdate=!1)}function r(m,f){m.opacity.value=f.opacity,f.color&&m.diffuse.value.copy(f.color),f.emissive&&m.emissive.value.copy(f.emissive).multiplyScalar(f.emissiveIntensity),f.map&&(m.map.value=f.map,t(f.map,m.mapTransform)),f.alphaMap&&(m.alphaMap.value=f.alphaMap,t(f.alphaMap,m.alphaMapTransform)),f.bumpMap&&(m.bumpMap.value=f.bumpMap,t(f.bumpMap,m.bumpMapTransform),m.bumpScale.value=f.bumpScale,f.side===kt&&(m.bumpScale.value*=-1)),f.normalMap&&(m.normalMap.value=f.normalMap,t(f.normalMap,m.normalMapTransform),m.normalScale.value.copy(f.normalScale),f.side===kt&&m.normalScale.value.negate()),f.displacementMap&&(m.displacementMap.value=f.displacementMap,t(f.displacementMap,m.displacementMapTransform),m.displacementScale.value=f.displacementScale,m.displacementBias.value=f.displacementBias),f.emissiveMap&&(m.emissiveMap.value=f.emissiveMap,t(f.emissiveMap,m.emissiveMapTransform)),f.specularMap&&(m.specularMap.value=f.specularMap,t(f.specularMap,m.specularMapTransform)),f.alphaTest>0&&(m.alphaTest.value=f.alphaTest);let _=e.get(f).envMap;if(_&&(m.envMap.value=_,m.flipEnvMap.value=_.isCubeTexture&&_.isRenderTargetTexture===!1?-1:1,m.reflectivity.value=f.reflectivity,m.ior.value=f.ior,m.refractionRatio.value=f.refractionRatio),f.lightMap){m.lightMap.value=f.lightMap;let y=i._useLegacyLights===!0?Math.PI:1;m.lightMapIntensity.value=f.lightMapIntensity*y,t(f.lightMap,m.lightMapTransform)}f.aoMap&&(m.aoMap.value=f.aoMap,m.aoMapIntensity.value=f.aoMapIntensity,t(f.aoMap,m.aoMapTransform))}function a(m,f){m.diffuse.value.copy(f.color),m.opacity.value=f.opacity,f.map&&(m.map.value=f.map,t(f.map,m.mapTransform))}function o(m,f){m.dashSize.value=f.dashSize,m.totalSize.value=f.dashSize+f.gapSize,m.scale.value=f.scale}function l(m,f,_,y){m.diffuse.value.copy(f.color),m.opacity.value=f.opacity,m.size.value=f.size*_,m.scale.value=y*.5,f.map&&(m.map.value=f.map,t(f.map,m.uvTransform)),f.alphaMap&&(m.alphaMap.value=f.alphaMap,t(f.alphaMap,m.alphaMapTransform)),f.alphaTest>0&&(m.alphaTest.value=f.alphaTest)}function d(m,f){m.diffuse.value.copy(f.color),m.opacity.value=f.opacity,m.rotation.value=f.rotation,f.map&&(m.map.value=f.map,t(f.map,m.mapTransform)),f.alphaMap&&(m.alphaMap.value=f.alphaMap,t(f.alphaMap,m.alphaMapTransform)),f.alphaTest>0&&(m.alphaTest.value=f.alphaTest)}function c(m,f){m.specular.value.copy(f.specular),m.shininess.value=Math.max(f.shininess,1e-4)}function h(m,f){f.gradientMap&&(m.gradientMap.value=f.gradientMap)}function u(m,f){m.metalness.value=f.metalness,f.metalnessMap&&(m.metalnessMap.value=f.metalnessMap,t(f.metalnessMap,m.metalnessMapTransform)),m.roughness.value=f.roughness,f.roughnessMap&&(m.roughnessMap.value=f.roughnessMap,t(f.roughnessMap,m.roughnessMapTransform)),e.get(f).envMap&&(m.envMapIntensity.value=f.envMapIntensity)}function p(m,f,_){m.ior.value=f.ior,f.sheen>0&&(m.sheenColor.value.copy(f.sheenColor).multiplyScalar(f.sheen),m.sheenRoughness.value=f.sheenRoughness,f.sheenColorMap&&(m.sheenColorMap.value=f.sheenColorMap,t(f.sheenColorMap,m.sheenColorMapTransform)),f.sheenRoughnessMap&&(m.sheenRoughnessMap.value=f.sheenRoughnessMap,t(f.sheenRoughnessMap,m.sheenRoughnessMapTransform))),f.clearcoat>0&&(m.clearcoat.value=f.clearcoat,m.clearcoatRoughness.value=f.clearcoatRoughness,f.clearcoatMap&&(m.clearcoatMap.value=f.clearcoatMap,t(f.clearcoatMap,m.clearcoatMapTransform)),f.clearcoatRoughnessMap&&(m.clearcoatRoughnessMap.value=f.clearcoatRoughnessMap,t(f.clearcoatRoughnessMap,m.clearcoatRoughnessMapTransform)),f.clearcoatNormalMap&&(m.clearcoatNormalMap.value=f.clearcoatNormalMap,t(f.clearcoatNormalMap,m.clearcoatNormalMapTransform),m.clearcoatNormalScale.value.copy(f.clearcoatNormalScale),f.side===kt&&m.clearcoatNormalScale.value.negate())),f.iridescence>0&&(m.iridescence.value=f.iridescence,m.iridescenceIOR.value=f.iridescenceIOR,m.iridescenceThicknessMinimum.value=f.iridescenceThicknessRange[0],m.iridescenceThicknessMaximum.value=f.iridescenceThicknessRange[1],f.iridescenceMap&&(m.iridescenceMap.value=f.iridescenceMap,t(f.iridescenceMap,m.iridescenceMapTransform)),f.iridescenceThicknessMap&&(m.iridescenceThicknessMap.value=f.iridescenceThicknessMap,t(f.iridescenceThicknessMap,m.iridescenceThicknessMapTransform))),f.transmission>0&&(m.transmission.value=f.transmission,m.transmissionSamplerMap.value=_.texture,m.transmissionSamplerSize.value.set(_.width,_.height),f.transmissionMap&&(m.transmissionMap.value=f.transmissionMap,t(f.transmissionMap,m.transmissionMapTransform)),m.thickness.value=f.thickness,f.thicknessMap&&(m.thicknessMap.value=f.thicknessMap,t(f.thicknessMap,m.thicknessMapTransform)),m.attenuationDistance.value=f.attenuationDistance,m.attenuationColor.value.copy(f.attenuationColor)),f.anisotropy>0&&(m.anisotropyVector.value.set(f.anisotropy*Math.cos(f.anisotropyRotation),f.anisotropy*Math.sin(f.anisotropyRotation)),f.anisotropyMap&&(m.anisotropyMap.value=f.anisotropyMap,t(f.anisotropyMap,m.anisotropyMapTransform))),m.specularIntensity.value=f.specularIntensity,m.specularColor.value.copy(f.specularColor),f.specularColorMap&&(m.specularColorMap.value=f.specularColorMap,t(f.specularColorMap,m.specularColorMapTransform)),f.specularIntensityMap&&(m.specularIntensityMap.value=f.specularIntensityMap,t(f.specularIntensityMap,m.specularIntensityMapTransform))}function x(m,f){f.matcap&&(m.matcap.value=f.matcap)}function g(m,f){let _=e.get(f).light;m.referencePosition.value.setFromMatrixPosition(_.matrixWorld),m.nearDistance.value=_.shadow.camera.near,m.farDistance.value=_.shadow.camera.far}return{refreshFogUniforms:n,refreshMaterialUniforms:s}}function S0(i,e,t,n){let s={},r={},a=[],o=t.isWebGL2?i.getParameter(i.MAX_UNIFORM_BUFFER_BINDINGS):0;function l(_,y){let M=y.program;n.uniformBlockBinding(_,M)}function d(_,y){let M=s[_.id];M===void 0&&(x(_),M=c(_),s[_.id]=M,_.addEventListener("dispose",m));let B=y.program;n.updateUBOMapping(_,B);let T=e.render.frame;r[_.id]!==T&&(u(_),r[_.id]=T)}function c(_){let y=h();_.__bindingPointIndex=y;let M=i.createBuffer(),B=_.__size,T=_.usage;return i.bindBuffer(i.UNIFORM_BUFFER,M),i.bufferData(i.UNIFORM_BUFFER,B,T),i.bindBuffer(i.UNIFORM_BUFFER,null),i.bindBufferBase(i.UNIFORM_BUFFER,y,M),M}function h(){for(let _=0;_<o;_++)if(a.indexOf(_)===-1)return a.push(_),_;return console.error("THREE.WebGLRenderer: Maximum number of simultaneously usable uniforms groups reached."),0}function u(_){let y=s[_.id],M=_.uniforms,B=_.__cache;i.bindBuffer(i.UNIFORM_BUFFER,y);for(let T=0,A=M.length;T<A;T++){let H=Array.isArray(M[T])?M[T]:[M[T]];for(let b=0,v=H.length;b<v;b++){let k=H[b];if(p(k,T,b,B)===!0){let W=k.__offset,ie=Array.isArray(k.value)?k.value:[k.value],D=0;for(let P=0;P<ie.length;P++){let V=ie[P],Y=g(V);typeof V=="number"||typeof V=="boolean"?(k.__data[0]=V,i.bufferSubData(i.UNIFORM_BUFFER,W+D,k.__data)):V.isMatrix3?(k.__data[0]=V.elements[0],k.__data[1]=V.elements[1],k.__data[2]=V.elements[2],k.__data[3]=0,k.__data[4]=V.elements[3],k.__data[5]=V.elements[4],k.__data[6]=V.elements[5],k.__data[7]=0,k.__data[8]=V.elements[6],k.__data[9]=V.elements[7],k.__data[10]=V.elements[8],k.__data[11]=0):(V.toArray(k.__data,D),D+=Y.storage/Float32Array.BYTES_PER_ELEMENT)}i.bufferSubData(i.UNIFORM_BUFFER,W,k.__data)}}}i.bindBuffer(i.UNIFORM_BUFFER,null)}function p(_,y,M,B){let T=_.value,A=y+"_"+M;if(B[A]===void 0)return typeof T=="number"||typeof T=="boolean"?B[A]=T:B[A]=T.clone(),!0;{let H=B[A];if(typeof T=="number"||typeof T=="boolean"){if(H!==T)return B[A]=T,!0}else if(H.equals(T)===!1)return H.copy(T),!0}return!1}function x(_){let y=_.uniforms,M=0,B=16;for(let A=0,H=y.length;A<H;A++){let b=Array.isArray(y[A])?y[A]:[y[A]];for(let v=0,k=b.length;v<k;v++){let W=b[v],ie=Array.isArray(W.value)?W.value:[W.value];for(let D=0,P=ie.length;D<P;D++){let V=ie[D],Y=g(V),X=M%B;X!==0&&B-X<Y.boundary&&(M+=B-X),W.__data=new Float32Array(Y.storage/Float32Array.BYTES_PER_ELEMENT),W.__offset=M,M+=Y.storage}}}let T=M%B;return T>0&&(M+=B-T),_.__size=M,_.__cache={},this}function g(_){let y={boundary:0,storage:0};return typeof _=="number"||typeof _=="boolean"?(y.boundary=4,y.storage=4):_.isVector2?(y.boundary=8,y.storage=8):_.isVector3||_.isColor?(y.boundary=16,y.storage=12):_.isVector4?(y.boundary=16,y.storage=16):_.isMatrix3?(y.boundary=48,y.storage=48):_.isMatrix4?(y.boundary=64,y.storage=64):_.isTexture?console.warn("THREE.WebGLRenderer: Texture samplers can not be part of an uniforms group."):console.warn("THREE.WebGLRenderer: Unsupported uniform value type.",_),y}function m(_){let y=_.target;y.removeEventListener("dispose",m);let M=a.indexOf(y.__bindingPointIndex);a.splice(M,1),i.deleteBuffer(s[y.id]),delete s[y.id],delete r[y.id]}function f(){for(let _ in s)i.deleteBuffer(s[_]);a=[],s={},r={}}return{bind:l,update:d,dispose:f}}var ls=class{constructor(e={}){let{canvas:t=wh(),context:n=null,depth:s=!0,stencil:r=!0,alpha:a=!1,antialias:o=!1,premultipliedAlpha:l=!0,preserveDrawingBuffer:d=!1,powerPreference:c="default",failIfMajorPerformanceCaveat:h=!1}=e;this.isWebGLRenderer=!0;let u;n!==null?u=n.getContextAttributes().alpha:u=a;let p=new Uint32Array(4),x=new Int32Array(4),g=null,m=null,f=[],_=[];this.domElement=t,this.debug={checkShaderErrors:!0,onShaderError:null},this.autoClear=!0,this.autoClearColor=!0,this.autoClearDepth=!0,this.autoClearStencil=!0,this.sortObjects=!0,this.clippingPlanes=[],this.localClippingEnabled=!1,this._outputColorSpace=bt,this._useLegacyLights=!1,this.toneMapping=Pn,this.toneMappingExposure=1;let y=this,M=!1,B=0,T=0,A=null,H=-1,b=null,v=new St,k=new St,W=null,ie=new Ge(0),D=0,P=t.width,V=t.height,Y=1,X=null,q=null,Z=new St(0,0,P,V),te=new St(0,0,P,V),he=!1,z=new as,j=!1,ue=!1,Se=null,ge=new Ke,De=new we,Le=new L,_e={background:null,fog:null,environment:null,overrideMaterial:null,isScene:!0};function We(){return A===null?Y:1}let F=n;function pt(C,I){for(let O=0;O<C.length;O++){let G=C[O],U=t.getContext(G,I);if(U!==null)return U}return null}try{let C={alpha:!0,depth:s,stencil:r,antialias:o,premultipliedAlpha:l,preserveDrawingBuffer:d,powerPreference:c,failIfMajorPerformanceCaveat:h};if("setAttribute"in t&&t.setAttribute("data-engine",`three.js r${ro}`),t.addEventListener("webglcontextlost",ae,!1),t.addEventListener("webglcontextrestored",R,!1),t.addEventListener("webglcontextcreationerror",se,!1),F===null){let I=["webgl2","webgl","experimental-webgl"];if(y.isWebGL1Renderer===!0&&I.shift(),F=pt(I,C),F===null)throw pt(I)?new Error("Error creating WebGL context with your selected attributes."):new Error("Error creating WebGL context.")}typeof WebGLRenderingContext<"u"&&F instanceof WebGLRenderingContext&&console.warn("THREE.WebGLRenderer: WebGL 1 support was deprecated in r153 and will be removed in r163."),F.getShaderPrecisionFormat===void 0&&(F.getShaderPrecisionFormat=function(){return{rangeMin:1,rangeMax:1,precision:1}})}catch(C){throw console.error("THREE.WebGLRenderer: "+C.message),C}let Ee,Te,me,Qe,Ie,E,S,N,ee,J,Q,xe,ce,fe,Me,Fe,K,qe,w,$,oe,ne,ye,ze;function Xe(){Ee=new Om(F),Te=new Lm(F,Ee,e),Ee.init(Te),ne=new x0(F,Ee,Te),me=new f0(F,Ee,Te),Qe=new Gm(F),Ie=new n0,E=new m0(F,Ee,me,Ie,Te,ne,Qe),S=new Pm(y),N=new Um(y),ee=new $h(F,Te),ye=new Bm(F,Ee,ee,Te),J=new km(F,ee,Qe,ye),Q=new qm(F,J,ee,Qe),w=new Wm(F,Te,E),Fe=new Im(Ie),xe=new t0(y,S,N,Ee,Te,ye,Fe),ce=new y0(y,Ie),fe=new s0,Me=new c0(Ee,Te),qe=new Rm(y,S,N,me,Q,u,l),K=new p0(y,Q,Te),ze=new S0(F,Qe,Te,me),$=new Dm(F,Ee,Qe,Te),oe=new Hm(F,Ee,Qe,Te),Qe.programs=xe.programs,y.capabilities=Te,y.extensions=Ee,y.properties=Ie,y.renderLists=fe,y.shadowMap=K,y.state=me,y.info=Qe}Xe();let ke=new Va(y,F);this.xr=ke,this.getContext=function(){return F},this.getContextAttributes=function(){return F.getContextAttributes()},this.forceContextLoss=function(){let C=Ee.get("WEBGL_lose_context");C&&C.loseContext()},this.forceContextRestore=function(){let C=Ee.get("WEBGL_lose_context");C&&C.restoreContext()},this.getPixelRatio=function(){return Y},this.setPixelRatio=function(C){C!==void 0&&(Y=C,this.setSize(P,V,!1))},this.getSize=function(C){return C.set(P,V)},this.setSize=function(C,I,O=!0){if(ke.isPresenting){console.warn("THREE.WebGLRenderer: Can't change size while VR device is presenting.");return}P=C,V=I,t.width=Math.floor(C*Y),t.height=Math.floor(I*Y),O===!0&&(t.style.width=C+"px",t.style.height=I+"px"),this.setViewport(0,0,C,I)},this.getDrawingBufferSize=function(C){return C.set(P*Y,V*Y).floor()},this.setDrawingBufferSize=function(C,I,O){P=C,V=I,Y=O,t.width=Math.floor(C*O),t.height=Math.floor(I*O),this.setViewport(0,0,C,I)},this.getCurrentViewport=function(C){return C.copy(v)},this.getViewport=function(C){return C.copy(Z)},this.setViewport=function(C,I,O,G){C.isVector4?Z.set(C.x,C.y,C.z,C.w):Z.set(C,I,O,G),me.viewport(v.copy(Z).multiplyScalar(Y).floor())},this.getScissor=function(C){return C.copy(te)},this.setScissor=function(C,I,O,G){C.isVector4?te.set(C.x,C.y,C.z,C.w):te.set(C,I,O,G),me.scissor(k.copy(te).multiplyScalar(Y).floor())},this.getScissorTest=function(){return he},this.setScissorTest=function(C){me.setScissorTest(he=C)},this.setOpaqueSort=function(C){X=C},this.setTransparentSort=function(C){q=C},this.getClearColor=function(C){return C.copy(qe.getClearColor())},this.setClearColor=function(){qe.setClearColor.apply(qe,arguments)},this.getClearAlpha=function(){return qe.getClearAlpha()},this.setClearAlpha=function(){qe.setClearAlpha.apply(qe,arguments)},this.clear=function(C=!0,I=!0,O=!0){let G=0;if(C){let U=!1;if(A!==null){let pe=A.texture.format;U=pe===Rd||pe===Td||pe===wd}if(U){let pe=A.texture.type,Ce=pe===Kt||pe===Dn||pe===oo||pe===jn||pe===Md||pe===Ad,Ae=qe.getClearColor(),Re=qe.getClearAlpha(),He=Ae.r,Pe=Ae.g,Ne=Ae.b;Ce?(p[0]=He,p[1]=Pe,p[2]=Ne,p[3]=Re,F.clearBufferuiv(F.COLOR,0,p)):(x[0]=He,x[1]=Pe,x[2]=Ne,x[3]=Re,F.clearBufferiv(F.COLOR,0,x))}else G|=F.COLOR_BUFFER_BIT}I&&(G|=F.DEPTH_BUFFER_BIT),O&&(G|=F.STENCIL_BUFFER_BIT,this.state.buffers.stencil.setMask(4294967295)),F.clear(G)},this.clearColor=function(){this.clear(!0,!1,!1)},this.clearDepth=function(){this.clear(!1,!0,!1)},this.clearStencil=function(){this.clear(!1,!1,!0)},this.dispose=function(){t.removeEventListener("webglcontextlost",ae,!1),t.removeEventListener("webglcontextrestored",R,!1),t.removeEventListener("webglcontextcreationerror",se,!1),fe.dispose(),Me.dispose(),Ie.dispose(),S.dispose(),N.dispose(),Q.dispose(),ye.dispose(),ze.dispose(),xe.dispose(),ke.dispose(),ke.removeEventListener("sessionstart",Tt),ke.removeEventListener("sessionend",Ze),Se&&(Se.dispose(),Se=null),Rt.stop()};function ae(C){C.preventDefault(),console.log("THREE.WebGLRenderer: Context Lost."),M=!0}function R(){console.log("THREE.WebGLRenderer: Context Restored."),M=!1;let C=Qe.autoReset,I=K.enabled,O=K.autoUpdate,G=K.needsUpdate,U=K.type;Xe(),Qe.autoReset=C,K.enabled=I,K.autoUpdate=O,K.needsUpdate=G,K.type=U}function se(C){console.error("THREE.WebGLRenderer: A WebGL context could not be created. Reason: ",C.statusMessage)}function re(C){let I=C.target;I.removeEventListener("dispose",re),ve(I)}function ve(C){be(C),Ie.remove(C)}function be(C){let I=Ie.get(C).programs;I!==void 0&&(I.forEach(function(O){xe.releaseProgram(O)}),C.isShaderMaterial&&xe.releaseShaderCache(C))}this.renderBufferDirect=function(C,I,O,G,U,pe){I===null&&(I=_e);let Ce=U.isMesh&&U.matrixWorld.determinant()<0,Ae=uu(C,I,O,G,U);me.setMaterial(G,Ce);let Re=O.index,He=1;if(G.wireframe===!0){if(Re=J.getWireframeAttribute(O),Re===void 0)return;He=2}let Pe=O.drawRange,Ne=O.attributes.position,dt=Pe.start*He,zt=(Pe.start+Pe.count)*He;pe!==null&&(dt=Math.max(dt,pe.start*He),zt=Math.min(zt,(pe.start+pe.count)*He)),Re!==null?(dt=Math.max(dt,0),zt=Math.min(zt,Re.count)):Ne!=null&&(dt=Math.max(dt,0),zt=Math.min(zt,Ne.count));let mt=zt-dt;if(mt<0||mt===1/0)return;ye.setup(U,G,Ae,O,Re);let mn,rt=$;if(Re!==null&&(mn=ee.get(Re),rt=oe,rt.setIndex(mn)),U.isMesh)G.wireframe===!0?(me.setLineWidth(G.wireframeLinewidth*We()),rt.setMode(F.LINES)):rt.setMode(F.TRIANGLES);else if(U.isLine){let Ve=G.linewidth;Ve===void 0&&(Ve=1),me.setLineWidth(Ve*We()),U.isLineSegments?rt.setMode(F.LINES):U.isLineLoop?rt.setMode(F.LINE_LOOP):rt.setMode(F.LINE_STRIP)}else U.isPoints?rt.setMode(F.POINTS):U.isSprite&&rt.setMode(F.TRIANGLES);if(U.isBatchedMesh)rt.renderMultiDraw(U._multiDrawStarts,U._multiDrawCounts,U._multiDrawCount);else if(U.isInstancedMesh)rt.renderInstances(dt,mt,U.count);else if(O.isInstancedBufferGeometry){let Ve=O._maxInstanceCount!==void 0?O._maxInstanceCount:1/0,zr=Math.min(O.instanceCount,Ve);rt.renderInstances(dt,mt,zr)}else rt.render(dt,mt)};function Ye(C,I,O){C.transparent===!0&&C.side===Ut&&C.forceSinglePass===!1?(C.side=kt,C.needsUpdate=!0,Es(C,I,O),C.side=Fn,C.needsUpdate=!0,Es(C,I,O),C.side=Ut):Es(C,I,O)}this.compile=function(C,I,O=null){O===null&&(O=C),m=Me.get(O),m.init(),_.push(m),O.traverseVisible(function(U){U.isLight&&U.layers.test(I.layers)&&(m.pushLight(U),U.castShadow&&m.pushShadow(U))}),C!==O&&C.traverseVisible(function(U){U.isLight&&U.layers.test(I.layers)&&(m.pushLight(U),U.castShadow&&m.pushShadow(U))}),m.setupLights(y._useLegacyLights);let G=new Set;return C.traverse(function(U){let pe=U.material;if(pe)if(Array.isArray(pe))for(let Ce=0;Ce<pe.length;Ce++){let Ae=pe[Ce];Ye(Ae,O,U),G.add(Ae)}else Ye(pe,O,U),G.add(pe)}),_.pop(),m=null,G},this.compileAsync=function(C,I,O=null){let G=this.compile(C,I,O);return new Promise(U=>{function pe(){if(G.forEach(function(Ce){Ie.get(Ce).currentProgram.isReady()&&G.delete(Ce)}),G.size===0){U(C);return}setTimeout(pe,10)}Ee.get("KHR_parallel_shader_compile")!==null?pe():setTimeout(pe,10)})};let $e=null;function ft(C){$e&&$e(C)}function Tt(){Rt.stop()}function Ze(){Rt.start()}let Rt=new Od;Rt.setAnimationLoop(ft),typeof self<"u"&&Rt.setContext(self),this.setAnimationLoop=function(C){$e=C,ke.setAnimationLoop(C),C===null?Rt.stop():Rt.start()},ke.addEventListener("sessionstart",Tt),ke.addEventListener("sessionend",Ze),this.render=function(C,I){if(I!==void 0&&I.isCamera!==!0){console.error("THREE.WebGLRenderer.render: camera is not an instance of THREE.Camera.");return}if(M===!0)return;C.matrixWorldAutoUpdate===!0&&C.updateMatrixWorld(),I.parent===null&&I.matrixWorldAutoUpdate===!0&&I.updateMatrixWorld(),ke.enabled===!0&&ke.isPresenting===!0&&(ke.cameraAutoUpdate===!0&&ke.updateCamera(I),I=ke.getCamera()),C.isScene===!0&&C.onBeforeRender(y,C,I,A),m=Me.get(C,_.length),m.init(),_.push(m),ge.multiplyMatrices(I.projectionMatrix,I.matrixWorldInverse),z.setFromProjectionMatrix(ge),ue=this.localClippingEnabled,j=Fe.init(this.clippingPlanes,ue),g=fe.get(C,f.length),g.init(),f.push(g),dn(C,I,0,y.sortObjects),g.finish(),y.sortObjects===!0&&g.sort(X,q),this.info.render.frame++,j===!0&&Fe.beginShadows();let O=m.state.shadowsArray;if(K.render(O,C,I),j===!0&&Fe.endShadows(),this.info.autoReset===!0&&this.info.reset(),qe.render(g,C),m.setupLights(y._useLegacyLights),I.isArrayCamera){let G=I.cameras;for(let U=0,pe=G.length;U<pe;U++){let Ce=G[U];Go(g,C,Ce,Ce.viewport)}}else Go(g,C,I);A!==null&&(E.updateMultisampleRenderTarget(A),E.updateRenderTargetMipmap(A)),C.isScene===!0&&C.onAfterRender(y,C,I),ye.resetDefaultState(),H=-1,b=null,_.pop(),_.length>0?m=_[_.length-1]:m=null,f.pop(),f.length>0?g=f[f.length-1]:g=null};function dn(C,I,O,G){if(C.visible===!1)return;if(C.layers.test(I.layers)){if(C.isGroup)O=C.renderOrder;else if(C.isLOD)C.autoUpdate===!0&&C.update(I);else if(C.isLight)m.pushLight(C),C.castShadow&&m.pushShadow(C);else if(C.isSprite){if(!C.frustumCulled||z.intersectsSprite(C)){G&&Le.setFromMatrixPosition(C.matrixWorld).applyMatrix4(ge);let Ce=Q.update(C),Ae=C.material;Ae.visible&&g.push(C,Ce,Ae,O,Le.z,null)}}else if((C.isMesh||C.isLine||C.isPoints)&&(!C.frustumCulled||z.intersectsObject(C))){let Ce=Q.update(C),Ae=C.material;if(G&&(C.boundingSphere!==void 0?(C.boundingSphere===null&&C.computeBoundingSphere(),Le.copy(C.boundingSphere.center)):(Ce.boundingSphere===null&&Ce.computeBoundingSphere(),Le.copy(Ce.boundingSphere.center)),Le.applyMatrix4(C.matrixWorld).applyMatrix4(ge)),Array.isArray(Ae)){let Re=Ce.groups;for(let He=0,Pe=Re.length;He<Pe;He++){let Ne=Re[He],dt=Ae[Ne.materialIndex];dt&&dt.visible&&g.push(C,Ce,dt,O,Le.z,Ne)}}else Ae.visible&&g.push(C,Ce,Ae,O,Le.z,null)}}let pe=C.children;for(let Ce=0,Ae=pe.length;Ce<Ae;Ce++)dn(pe[Ce],I,O,G)}function Go(C,I,O,G){let U=C.opaque,pe=C.transmissive,Ce=C.transparent;m.setupLightsView(O),j===!0&&Fe.setGlobalState(y.clippingPlanes,O),pe.length>0&&cu(U,pe,I,O),G&&me.viewport(v.copy(G)),U.length>0&&Cs(U,I,O),pe.length>0&&Cs(pe,I,O),Ce.length>0&&Cs(Ce,I,O),me.buffers.depth.setTest(!0),me.buffers.depth.setMask(!0),me.buffers.color.setMask(!0),me.setPolygonOffset(!1)}function cu(C,I,O,G){if((O.isScene===!0?O.overrideMaterial:null)!==null)return;let pe=Te.isWebGL2;Se===null&&(Se=new rn(1,1,{generateMipmaps:!0,type:Ee.has("EXT_color_buffer_half_float")?ns:Kt,minFilter:Zn,samples:pe?4:0})),y.getDrawingBufferSize(De),pe?Se.setSize(De.x,De.y):Se.setSize(nr(De.x),nr(De.y));let Ce=y.getRenderTarget();y.setRenderTarget(Se),y.getClearColor(ie),D=y.getClearAlpha(),D<1&&y.setClearColor(16777215,.5),y.clear();let Ae=y.toneMapping;y.toneMapping=Pn,Cs(C,O,G),E.updateMultisampleRenderTarget(Se),E.updateRenderTargetMipmap(Se);let Re=!1;for(let He=0,Pe=I.length;He<Pe;He++){let Ne=I[He],dt=Ne.object,zt=Ne.geometry,mt=Ne.material,mn=Ne.group;if(mt.side===Ut&&dt.layers.test(G.layers)){let rt=mt.side;mt.side=kt,mt.needsUpdate=!0,zo(dt,O,G,zt,mt,mn),mt.side=rt,mt.needsUpdate=!0,Re=!0}}Re===!0&&(E.updateMultisampleRenderTarget(Se),E.updateRenderTargetMipmap(Se)),y.setRenderTarget(Ce),y.setClearColor(ie,D),y.toneMapping=Ae}function Cs(C,I,O){let G=I.isScene===!0?I.overrideMaterial:null;for(let U=0,pe=C.length;U<pe;U++){let Ce=C[U],Ae=Ce.object,Re=Ce.geometry,He=G===null?Ce.material:G,Pe=Ce.group;Ae.layers.test(O.layers)&&zo(Ae,I,O,Re,He,Pe)}}function zo(C,I,O,G,U,pe){C.onBeforeRender(y,I,O,G,U,pe),C.modelViewMatrix.multiplyMatrices(O.matrixWorldInverse,C.matrixWorld),C.normalMatrix.getNormalMatrix(C.modelViewMatrix),U.onBeforeRender(y,I,O,G,C,pe),U.transparent===!0&&U.side===Ut&&U.forceSinglePass===!1?(U.side=kt,U.needsUpdate=!0,y.renderBufferDirect(O,I,G,U,C,pe),U.side=Fn,U.needsUpdate=!0,y.renderBufferDirect(O,I,G,U,C,pe),U.side=Ut):y.renderBufferDirect(O,I,G,U,C,pe),C.onAfterRender(y,I,O,G,U,pe)}function Es(C,I,O){I.isScene!==!0&&(I=_e);let G=Ie.get(C),U=m.state.lights,pe=m.state.shadowsArray,Ce=U.state.version,Ae=xe.getParameters(C,U.state,pe,I,O),Re=xe.getProgramCacheKey(Ae),He=G.programs;G.environment=C.isMeshStandardMaterial?I.environment:null,G.fog=I.fog,G.envMap=(C.isMeshStandardMaterial?N:S).get(C.envMap||G.environment),He===void 0&&(C.addEventListener("dispose",re),He=new Map,G.programs=He);let Pe=He.get(Re);if(Pe!==void 0){if(G.currentProgram===Pe&&G.lightsStateVersion===Ce)return Wo(C,Ae),Pe}else Ae.uniforms=xe.getUniforms(C),C.onBuild(O,Ae,y),C.onBeforeCompile(Ae,y),Pe=xe.acquireProgram(Ae,Re),He.set(Re,Pe),G.uniforms=Ae.uniforms;let Ne=G.uniforms;return(!C.isShaderMaterial&&!C.isRawShaderMaterial||C.clipping===!0)&&(Ne.clippingPlanes=Fe.uniform),Wo(C,Ae),G.needsLights=pu(C),G.lightsStateVersion=Ce,G.needsLights&&(Ne.ambientLightColor.value=U.state.ambient,Ne.lightProbe.value=U.state.probe,Ne.directionalLights.value=U.state.directional,Ne.directionalLightShadows.value=U.state.directionalShadow,Ne.spotLights.value=U.state.spot,Ne.spotLightShadows.value=U.state.spotShadow,Ne.rectAreaLights.value=U.state.rectArea,Ne.ltc_1.value=U.state.rectAreaLTC1,Ne.ltc_2.value=U.state.rectAreaLTC2,Ne.pointLights.value=U.state.point,Ne.pointLightShadows.value=U.state.pointShadow,Ne.hemisphereLights.value=U.state.hemi,Ne.directionalShadowMap.value=U.state.directionalShadowMap,Ne.directionalShadowMatrix.value=U.state.directionalShadowMatrix,Ne.spotShadowMap.value=U.state.spotShadowMap,Ne.spotLightMatrix.value=U.state.spotLightMatrix,Ne.spotLightMap.value=U.state.spotLightMap,Ne.pointShadowMap.value=U.state.pointShadowMap,Ne.pointShadowMatrix.value=U.state.pointShadowMatrix),G.currentProgram=Pe,G.uniformsList=null,Pe}function Vo(C){if(C.uniformsList===null){let I=C.currentProgram.getUniforms();C.uniformsList=Pi.seqWithValue(I.seq,C.uniforms)}return C.uniformsList}function Wo(C,I){let O=Ie.get(C);O.outputColorSpace=I.outputColorSpace,O.batching=I.batching,O.instancing=I.instancing,O.instancingColor=I.instancingColor,O.skinning=I.skinning,O.morphTargets=I.morphTargets,O.morphNormals=I.morphNormals,O.morphColors=I.morphColors,O.morphTargetsCount=I.morphTargetsCount,O.numClippingPlanes=I.numClippingPlanes,O.numIntersection=I.numClipIntersection,O.vertexAlphas=I.vertexAlphas,O.vertexTangents=I.vertexTangents,O.toneMapping=I.toneMapping}function uu(C,I,O,G,U){I.isScene!==!0&&(I=_e),E.resetTextureUnits();let pe=I.fog,Ce=G.isMeshStandardMaterial?I.environment:null,Ae=A===null?y.outputColorSpace:A.isXRRenderTarget===!0?A.texture.colorSpace:sn,Re=(G.isMeshStandardMaterial?N:S).get(G.envMap||Ce),He=G.vertexColors===!0&&!!O.attributes.color&&O.attributes.color.itemSize===4,Pe=!!O.attributes.tangent&&(!!G.normalMap||G.anisotropy>0),Ne=!!O.morphAttributes.position,dt=!!O.morphAttributes.normal,zt=!!O.morphAttributes.color,mt=Pn;G.toneMapped&&(A===null||A.isXRRenderTarget===!0)&&(mt=y.toneMapping);let mn=O.morphAttributes.position||O.morphAttributes.normal||O.morphAttributes.color,rt=mn!==void 0?mn.length:0,Ve=Ie.get(G),zr=m.state.lights;if(j===!0&&(ue===!0||C!==b)){let Yt=C===b&&G.id===H;Fe.setState(G,C,Yt)}let ot=!1;G.version===Ve.__version?(Ve.needsLights&&Ve.lightsStateVersion!==zr.state.version||Ve.outputColorSpace!==Ae||U.isBatchedMesh&&Ve.batching===!1||!U.isBatchedMesh&&Ve.batching===!0||U.isInstancedMesh&&Ve.instancing===!1||!U.isInstancedMesh&&Ve.instancing===!0||U.isSkinnedMesh&&Ve.skinning===!1||!U.isSkinnedMesh&&Ve.skinning===!0||U.isInstancedMesh&&Ve.instancingColor===!0&&U.instanceColor===null||U.isInstancedMesh&&Ve.instancingColor===!1&&U.instanceColor!==null||Ve.envMap!==Re||G.fog===!0&&Ve.fog!==pe||Ve.numClippingPlanes!==void 0&&(Ve.numClippingPlanes!==Fe.numPlanes||Ve.numIntersection!==Fe.numIntersection)||Ve.vertexAlphas!==He||Ve.vertexTangents!==Pe||Ve.morphTargets!==Ne||Ve.morphNormals!==dt||Ve.morphColors!==zt||Ve.toneMapping!==mt||Te.isWebGL2===!0&&Ve.morphTargetsCount!==rt)&&(ot=!0):(ot=!0,Ve.__version=G.version);let Hn=Ve.currentProgram;ot===!0&&(Hn=Es(G,I,U));let qo=!1,qi=!1,Vr=!1,Ct=Hn.getUniforms(),Gn=Ve.uniforms;if(me.useProgram(Hn.program)&&(qo=!0,qi=!0,Vr=!0),G.id!==H&&(H=G.id,qi=!0),qo||b!==C){Ct.setValue(F,"projectionMatrix",C.projectionMatrix),Ct.setValue(F,"viewMatrix",C.matrixWorldInverse);let Yt=Ct.map.cameraPosition;Yt!==void 0&&Yt.setValue(F,Le.setFromMatrixPosition(C.matrixWorld)),Te.logarithmicDepthBuffer&&Ct.setValue(F,"logDepthBufFC",2/(Math.log(C.far+1)/Math.LN2)),(G.isMeshPhongMaterial||G.isMeshToonMaterial||G.isMeshLambertMaterial||G.isMeshBasicMaterial||G.isMeshStandardMaterial||G.isShaderMaterial)&&Ct.setValue(F,"isOrthographic",C.isOrthographicCamera===!0),b!==C&&(b=C,qi=!0,Vr=!0)}if(U.isSkinnedMesh){Ct.setOptional(F,U,"bindMatrix"),Ct.setOptional(F,U,"bindMatrixInverse");let Yt=U.skeleton;Yt&&(Te.floatVertexTextures?(Yt.boneTexture===null&&Yt.computeBoneTexture(),Ct.setValue(F,"boneTexture",Yt.boneTexture,E)):console.warn("THREE.WebGLRenderer: SkinnedMesh can only be used with WebGL 2. With WebGL 1 OES_texture_float and vertex textures support is required."))}U.isBatchedMesh&&(Ct.setOptional(F,U,"batchingTexture"),Ct.setValue(F,"batchingTexture",U._matricesTexture,E));let Wr=O.morphAttributes;if((Wr.position!==void 0||Wr.normal!==void 0||Wr.color!==void 0&&Te.isWebGL2===!0)&&w.update(U,O,Hn),(qi||Ve.receiveShadow!==U.receiveShadow)&&(Ve.receiveShadow=U.receiveShadow,Ct.setValue(F,"receiveShadow",U.receiveShadow)),G.isMeshGouraudMaterial&&G.envMap!==null&&(Gn.envMap.value=Re,Gn.flipEnvMap.value=Re.isCubeTexture&&Re.isRenderTargetTexture===!1?-1:1),qi&&(Ct.setValue(F,"toneMappingExposure",y.toneMappingExposure),Ve.needsLights&&hu(Gn,Vr),pe&&G.fog===!0&&ce.refreshFogUniforms(Gn,pe),ce.refreshMaterialUniforms(Gn,G,Y,V,Se),Pi.upload(F,Vo(Ve),Gn,E)),G.isShaderMaterial&&G.uniformsNeedUpdate===!0&&(Pi.upload(F,Vo(Ve),Gn,E),G.uniformsNeedUpdate=!1),G.isSpriteMaterial&&Ct.setValue(F,"center",U.center),Ct.setValue(F,"modelViewMatrix",U.modelViewMatrix),Ct.setValue(F,"normalMatrix",U.normalMatrix),Ct.setValue(F,"modelMatrix",U.matrixWorld),G.isShaderMaterial||G.isRawShaderMaterial){let Yt=G.uniformsGroups;for(let qr=0,fu=Yt.length;qr<fu;qr++)if(Te.isWebGL2){let Xo=Yt[qr];ze.update(Xo,Hn),ze.bind(Xo,Hn)}else console.warn("THREE.WebGLRenderer: Uniform Buffer Objects can only be used with WebGL 2.")}return Hn}function hu(C,I){C.ambientLightColor.needsUpdate=I,C.lightProbe.needsUpdate=I,C.directionalLights.needsUpdate=I,C.directionalLightShadows.needsUpdate=I,C.pointLights.needsUpdate=I,C.pointLightShadows.needsUpdate=I,C.spotLights.needsUpdate=I,C.spotLightShadows.needsUpdate=I,C.rectAreaLights.needsUpdate=I,C.hemisphereLights.needsUpdate=I}function pu(C){return C.isMeshLambertMaterial||C.isMeshToonMaterial||C.isMeshPhongMaterial||C.isMeshStandardMaterial||C.isShadowMaterial||C.isShaderMaterial&&C.lights===!0}this.getActiveCubeFace=function(){return B},this.getActiveMipmapLevel=function(){return T},this.getRenderTarget=function(){return A},this.setRenderTargetTextures=function(C,I,O){Ie.get(C.texture).__webglTexture=I,Ie.get(C.depthTexture).__webglTexture=O;let G=Ie.get(C);G.__hasExternalTextures=!0,G.__hasExternalTextures&&(G.__autoAllocateDepthBuffer=O===void 0,G.__autoAllocateDepthBuffer||Ee.has("WEBGL_multisampled_render_to_texture")===!0&&(console.warn("THREE.WebGLRenderer: Render-to-texture extension was disabled because an external texture was provided"),G.__useRenderToTexture=!1))},this.setRenderTargetFramebuffer=function(C,I){let O=Ie.get(C);O.__webglFramebuffer=I,O.__useDefaultFramebuffer=I===void 0},this.setRenderTarget=function(C,I=0,O=0){A=C,B=I,T=O;let G=!0,U=null,pe=!1,Ce=!1;if(C){let Re=Ie.get(C);Re.__useDefaultFramebuffer!==void 0?(me.bindFramebuffer(F.FRAMEBUFFER,null),G=!1):Re.__webglFramebuffer===void 0?E.setupRenderTarget(C):Re.__hasExternalTextures&&E.rebindTextures(C,Ie.get(C.texture).__webglTexture,Ie.get(C.depthTexture).__webglTexture);let He=C.texture;(He.isData3DTexture||He.isDataArrayTexture||He.isCompressedArrayTexture)&&(Ce=!0);let Pe=Ie.get(C).__webglFramebuffer;C.isWebGLCubeRenderTarget?(Array.isArray(Pe[I])?U=Pe[I][O]:U=Pe[I],pe=!0):Te.isWebGL2&&C.samples>0&&E.useMultisampledRTT(C)===!1?U=Ie.get(C).__webglMultisampledFramebuffer:Array.isArray(Pe)?U=Pe[O]:U=Pe,v.copy(C.viewport),k.copy(C.scissor),W=C.scissorTest}else v.copy(Z).multiplyScalar(Y).floor(),k.copy(te).multiplyScalar(Y).floor(),W=he;if(me.bindFramebuffer(F.FRAMEBUFFER,U)&&Te.drawBuffers&&G&&me.drawBuffers(C,U),me.viewport(v),me.scissor(k),me.setScissorTest(W),pe){let Re=Ie.get(C.texture);F.framebufferTexture2D(F.FRAMEBUFFER,F.COLOR_ATTACHMENT0,F.TEXTURE_CUBE_MAP_POSITIVE_X+I,Re.__webglTexture,O)}else if(Ce){let Re=Ie.get(C.texture),He=I||0;F.framebufferTextureLayer(F.FRAMEBUFFER,F.COLOR_ATTACHMENT0,Re.__webglTexture,O||0,He)}H=-1},this.readRenderTargetPixels=function(C,I,O,G,U,pe,Ce){if(!(C&&C.isWebGLRenderTarget)){console.error("THREE.WebGLRenderer.readRenderTargetPixels: renderTarget is not THREE.WebGLRenderTarget.");return}let Ae=Ie.get(C).__webglFramebuffer;if(C.isWebGLCubeRenderTarget&&Ce!==void 0&&(Ae=Ae[Ce]),Ae){me.bindFramebuffer(F.FRAMEBUFFER,Ae);try{let Re=C.texture,He=Re.format,Pe=Re.type;if(He!==yt&&ne.convert(He)!==F.getParameter(F.IMPLEMENTATION_COLOR_READ_FORMAT)){console.error("THREE.WebGLRenderer.readRenderTargetPixels: renderTarget is not in RGBA or implementation defined format.");return}let Ne=Pe===ns&&(Ee.has("EXT_color_buffer_half_float")||Te.isWebGL2&&Ee.has("EXT_color_buffer_float"));if(Pe!==Kt&&ne.convert(Pe)!==F.getParameter(F.IMPLEMENTATION_COLOR_READ_TYPE)&&!(Pe===Ln&&(Te.isWebGL2||Ee.has("OES_texture_float")||Ee.has("WEBGL_color_buffer_float")))&&!Ne){console.error("THREE.WebGLRenderer.readRenderTargetPixels: renderTarget is not in UnsignedByteType or implementation defined type.");return}I>=0&&I<=C.width-G&&O>=0&&O<=C.height-U&&F.readPixels(I,O,G,U,ne.convert(He),ne.convert(Pe),pe)}finally{let Re=A!==null?Ie.get(A).__webglFramebuffer:null;me.bindFramebuffer(F.FRAMEBUFFER,Re)}}},this.copyFramebufferToTexture=function(C,I,O=0){let G=Math.pow(2,-O),U=Math.floor(I.image.width*G),pe=Math.floor(I.image.height*G);E.setTexture2D(I,0),F.copyTexSubImage2D(F.TEXTURE_2D,O,0,0,C.x,C.y,U,pe),me.unbindTexture()},this.copyTextureToTexture=function(C,I,O,G=0){let U=I.image.width,pe=I.image.height,Ce=ne.convert(O.format),Ae=ne.convert(O.type);E.setTexture2D(O,0),F.pixelStorei(F.UNPACK_FLIP_Y_WEBGL,O.flipY),F.pixelStorei(F.UNPACK_PREMULTIPLY_ALPHA_WEBGL,O.premultiplyAlpha),F.pixelStorei(F.UNPACK_ALIGNMENT,O.unpackAlignment),I.isDataTexture?F.texSubImage2D(F.TEXTURE_2D,G,C.x,C.y,U,pe,Ce,Ae,I.image.data):I.isCompressedTexture?F.compressedTexSubImage2D(F.TEXTURE_2D,G,C.x,C.y,I.mipmaps[0].width,I.mipmaps[0].height,Ce,I.mipmaps[0].data):F.texSubImage2D(F.TEXTURE_2D,G,C.x,C.y,Ce,Ae,I.image),G===0&&O.generateMipmaps&&F.generateMipmap(F.TEXTURE_2D),me.unbindTexture()},this.copyTextureToTexture3D=function(C,I,O,G,U=0){if(y.isWebGL1Renderer){console.warn("THREE.WebGLRenderer.copyTextureToTexture3D: can only be used with WebGL2.");return}let pe=C.max.x-C.min.x+1,Ce=C.max.y-C.min.y+1,Ae=C.max.z-C.min.z+1,Re=ne.convert(G.format),He=ne.convert(G.type),Pe;if(G.isData3DTexture)E.setTexture3D(G,0),Pe=F.TEXTURE_3D;else if(G.isDataArrayTexture||G.isCompressedArrayTexture)E.setTexture2DArray(G,0),Pe=F.TEXTURE_2D_ARRAY;else{console.warn("THREE.WebGLRenderer.copyTextureToTexture3D: only supports THREE.DataTexture3D and THREE.DataTexture2DArray.");return}F.pixelStorei(F.UNPACK_FLIP_Y_WEBGL,G.flipY),F.pixelStorei(F.UNPACK_PREMULTIPLY_ALPHA_WEBGL,G.premultiplyAlpha),F.pixelStorei(F.UNPACK_ALIGNMENT,G.unpackAlignment);let Ne=F.getParameter(F.UNPACK_ROW_LENGTH),dt=F.getParameter(F.UNPACK_IMAGE_HEIGHT),zt=F.getParameter(F.UNPACK_SKIP_PIXELS),mt=F.getParameter(F.UNPACK_SKIP_ROWS),mn=F.getParameter(F.UNPACK_SKIP_IMAGES),rt=O.isCompressedTexture?O.mipmaps[U]:O.image;F.pixelStorei(F.UNPACK_ROW_LENGTH,rt.width),F.pixelStorei(F.UNPACK_IMAGE_HEIGHT,rt.height),F.pixelStorei(F.UNPACK_SKIP_PIXELS,C.min.x),F.pixelStorei(F.UNPACK_SKIP_ROWS,C.min.y),F.pixelStorei(F.UNPACK_SKIP_IMAGES,C.min.z),O.isDataTexture||O.isData3DTexture?F.texSubImage3D(Pe,U,I.x,I.y,I.z,pe,Ce,Ae,Re,He,rt.data):O.isCompressedArrayTexture?(console.warn("THREE.WebGLRenderer.copyTextureToTexture3D: untested support for compressed srcTexture."),F.compressedTexSubImage3D(Pe,U,I.x,I.y,I.z,pe,Ce,Ae,Re,rt.data)):F.texSubImage3D(Pe,U,I.x,I.y,I.z,pe,Ce,Ae,Re,He,rt),F.pixelStorei(F.UNPACK_ROW_LENGTH,Ne),F.pixelStorei(F.UNPACK_IMAGE_HEIGHT,dt),F.pixelStorei(F.UNPACK_SKIP_PIXELS,zt),F.pixelStorei(F.UNPACK_SKIP_ROWS,mt),F.pixelStorei(F.UNPACK_SKIP_IMAGES,mn),U===0&&G.generateMipmaps&&F.generateMipmap(Pe),me.unbindTexture()},this.initTexture=function(C){C.isCubeTexture?E.setTextureCube(C,0):C.isData3DTexture?E.setTexture3D(C,0):C.isDataArrayTexture||C.isCompressedArrayTexture?E.setTexture2DArray(C,0):E.setTexture2D(C,0),me.unbindTexture()},this.resetState=function(){B=0,T=0,A=null,me.reset(),ye.reset()},typeof __THREE_DEVTOOLS__<"u"&&__THREE_DEVTOOLS__.dispatchEvent(new CustomEvent("observe",{detail:this}))}get coordinateSystem(){return En}get outputColorSpace(){return this._outputColorSpace}set outputColorSpace(e){this._outputColorSpace=e;let t=this.getContext();t.drawingBufferColorSpace=e===co?"display-p3":"srgb",t.unpackColorSpace=je.workingColorSpace===_r?"display-p3":"srgb"}get outputEncoding(){return console.warn("THREE.WebGLRenderer: Property .outputEncoding has been removed. Use .outputColorSpace instead."),this.outputColorSpace===bt?Jn:Dd}set outputEncoding(e){console.warn("THREE.WebGLRenderer: Property .outputEncoding has been removed. Use .outputColorSpace instead."),this.outputColorSpace=e===Jn?bt:sn}get useLegacyLights(){return console.warn("THREE.WebGLRenderer: The property .useLegacyLights has been deprecated. Migrate your lighting according to the following guide: https://discourse.threejs.org/t/updates-to-lighting-in-three-js-r155/53733."),this._useLegacyLights}set useLegacyLights(e){console.warn("THREE.WebGLRenderer: The property .useLegacyLights has been deprecated. Migrate your lighting according to the following guide: https://discourse.threejs.org/t/updates-to-lighting-in-three-js-r155/53733."),this._useLegacyLights=e}},Wa=class extends ls{};Wa.prototype.isWebGL1Renderer=!0;var hr=class extends Pt{constructor(){super(),this.isScene=!0,this.type="Scene",this.background=null,this.environment=null,this.fog=null,this.backgroundBlurriness=0,this.backgroundIntensity=1,this.overrideMaterial=null,typeof __THREE_DEVTOOLS__<"u"&&__THREE_DEVTOOLS__.dispatchEvent(new CustomEvent("observe",{detail:this}))}copy(e,t){return super.copy(e,t),e.background!==null&&(this.background=e.background.clone()),e.environment!==null&&(this.environment=e.environment.clone()),e.fog!==null&&(this.fog=e.fog.clone()),this.backgroundBlurriness=e.backgroundBlurriness,this.backgroundIntensity=e.backgroundIntensity,e.overrideMaterial!==null&&(this.overrideMaterial=e.overrideMaterial.clone()),this.matrixAutoUpdate=e.matrixAutoUpdate,this}toJSON(e){let t=super.toJSON(e);return this.fog!==null&&(t.object.fog=this.fog.toJSON()),this.backgroundBlurriness>0&&(t.object.backgroundBlurriness=this.backgroundBlurriness),this.backgroundIntensity!==1&&(t.object.backgroundIntensity=this.backgroundIntensity),t}};var Mn=class extends It{constructor(e=null,t=1,n=1,s,r,a,o,l,d=lt,c=lt,h,u){super(null,a,o,l,d,c,s,r,h,u),this.isDataTexture=!0,this.image={data:e,width:t,height:n},this.generateMipmaps=!1,this.flipY=!1,this.unpackAlignment=1}};var pr=class extends st{constructor(e,t,n,s=1){super(e,t,n),this.isInstancedBufferAttribute=!0,this.meshPerAttribute=s}copy(e){return super.copy(e),this.meshPerAttribute=e.meshPerAttribute,this}toJSON(){let e=super.toJSON();return e.meshPerAttribute=this.meshPerAttribute,e.isInstancedBufferAttribute=!0,e}},wi=new Ke,fd=new Ke,qs=[],md=new vn,b0=new Ke,Ki=new tt,Ji=new _n,fr=class extends tt{constructor(e,t,n){super(e,t),this.isInstancedMesh=!0,this.instanceMatrix=new pr(new Float32Array(n*16),16),this.instanceColor=null,this.count=n,this.boundingBox=null,this.boundingSphere=null;for(let s=0;s<n;s++)this.setMatrixAt(s,b0)}computeBoundingBox(){let e=this.geometry,t=this.count;this.boundingBox===null&&(this.boundingBox=new vn),e.boundingBox===null&&e.computeBoundingBox(),this.boundingBox.makeEmpty();for(let n=0;n<t;n++)this.getMatrixAt(n,wi),md.copy(e.boundingBox).applyMatrix4(wi),this.boundingBox.union(md)}computeBoundingSphere(){let e=this.geometry,t=this.count;this.boundingSphere===null&&(this.boundingSphere=new _n),e.boundingSphere===null&&e.computeBoundingSphere(),this.boundingSphere.makeEmpty();for(let n=0;n<t;n++)this.getMatrixAt(n,wi),Ji.copy(e.boundingSphere).applyMatrix4(wi),this.boundingSphere.union(Ji)}copy(e,t){return super.copy(e,t),this.instanceMatrix.copy(e.instanceMatrix),e.instanceColor!==null&&(this.instanceColor=e.instanceColor.clone()),this.count=e.count,e.boundingBox!==null&&(this.boundingBox=e.boundingBox.clone()),e.boundingSphere!==null&&(this.boundingSphere=e.boundingSphere.clone()),this}getColorAt(e,t){t.fromArray(this.instanceColor.array,e*3)}getMatrixAt(e,t){t.fromArray(this.instanceMatrix.array,e*16)}raycast(e,t){let n=this.matrixWorld,s=this.count;if(Ki.geometry=this.geometry,Ki.material=this.material,Ki.material!==void 0&&(this.boundingSphere===null&&this.computeBoundingSphere(),Ji.copy(this.boundingSphere),Ji.applyMatrix4(n),e.ray.intersectsSphere(Ji)!==!1))for(let r=0;r<s;r++){this.getMatrixAt(r,wi),fd.multiplyMatrices(n,wi),Ki.matrixWorld=fd,Ki.raycast(e,qs);for(let a=0,o=qs.length;a<o;a++){let l=qs[a];l.instanceId=r,l.object=this,t.push(l)}qs.length=0}}setColorAt(e,t){this.instanceColor===null&&(this.instanceColor=new pr(new Float32Array(this.instanceMatrix.count*3),3)),t.toArray(this.instanceColor.array,e*3)}setMatrixAt(e,t){t.toArray(this.instanceMatrix.array,e*16)}updateMorphTargets(){}dispose(){this.dispatchEvent({type:"dispose"})}};var ds=class extends Un{constructor(e){super(),this.isLineBasicMaterial=!0,this.type="LineBasicMaterial",this.color=new Ge(16777215),this.map=null,this.linewidth=1,this.linecap="round",this.linejoin="round",this.fog=!0,this.setValues(e)}copy(e){return super.copy(e),this.color.copy(e.color),this.map=e.map,this.linewidth=e.linewidth,this.linecap=e.linecap,this.linejoin=e.linejoin,this.fog=e.fog,this}},xd=new L,gd=new L,yd=new Ke,Ca=new Qn,Xs=new _n,qa=class extends Pt{constructor(e=new At,t=new ds){super(),this.isLine=!0,this.type="Line",this.geometry=e,this.material=t,this.updateMorphTargets()}copy(e,t){return super.copy(e,t),this.material=Array.isArray(e.material)?e.material.slice():e.material,this.geometry=e.geometry,this}computeLineDistances(){let e=this.geometry;if(e.index===null){let t=e.attributes.position,n=[0];for(let s=1,r=t.count;s<r;s++)xd.fromBufferAttribute(t,s-1),gd.fromBufferAttribute(t,s),n[s]=n[s-1],n[s]+=xd.distanceTo(gd);e.setAttribute("lineDistance",new qt(n,1))}else console.warn("THREE.Line.computeLineDistances(): Computation only possible with non-indexed BufferGeometry.");return this}raycast(e,t){let n=this.geometry,s=this.matrixWorld,r=e.params.Line.threshold,a=n.drawRange;if(n.boundingSphere===null&&n.computeBoundingSphere(),Xs.copy(n.boundingSphere),Xs.applyMatrix4(s),Xs.radius+=r,e.ray.intersectsSphere(Xs)===!1)return;yd.copy(s).invert(),Ca.copy(e.ray).applyMatrix4(yd);let o=r/((this.scale.x+this.scale.y+this.scale.z)/3),l=o*o,d=new L,c=new L,h=new L,u=new L,p=this.isLineSegments?2:1,x=n.index,m=n.attributes.position;if(x!==null){let f=Math.max(0,a.start),_=Math.min(x.count,a.start+a.count);for(let y=f,M=_-1;y<M;y+=p){let B=x.getX(y),T=x.getX(y+1);if(d.fromBufferAttribute(m,B),c.fromBufferAttribute(m,T),Ca.distanceSqToSegment(d,c,u,h)>l)continue;u.applyMatrix4(this.matrixWorld);let H=e.ray.origin.distanceTo(u);H<e.near||H>e.far||t.push({distance:H,point:h.clone().applyMatrix4(this.matrixWorld),index:y,face:null,faceIndex:null,object:this})}}else{let f=Math.max(0,a.start),_=Math.min(m.count,a.start+a.count);for(let y=f,M=_-1;y<M;y+=p){if(d.fromBufferAttribute(m,y),c.fromBufferAttribute(m,y+1),Ca.distanceSqToSegment(d,c,u,h)>l)continue;u.applyMatrix4(this.matrixWorld);let T=e.ray.origin.distanceTo(u);T<e.near||T>e.far||t.push({distance:T,point:h.clone().applyMatrix4(this.matrixWorld),index:y,face:null,faceIndex:null,object:this})}}}updateMorphTargets(){let t=this.geometry.morphAttributes,n=Object.keys(t);if(n.length>0){let s=t[n[0]];if(s!==void 0){this.morphTargetInfluences=[],this.morphTargetDictionary={};for(let r=0,a=s.length;r<a;r++){let o=s[r].name||String(r);this.morphTargetInfluences.push(0),this.morphTargetDictionary[o]=r}}}}};var mr=class extends qa{constructor(e,t){super(e,t),this.isLineLoop=!0,this.type="LineLoop"}};var xr=class extends It{constructor(e,t,n,s,r,a,o,l,d){super(e,t,n,s,r,a,o,l,d),this.isCanvasTexture=!0,this.needsUpdate=!0}};var gr=class i extends At{constructor(e=1,t=1,n=1,s=32,r=1,a=!1,o=0,l=Math.PI*2){super(),this.type="CylinderGeometry",this.parameters={radiusTop:e,radiusBottom:t,height:n,radialSegments:s,heightSegments:r,openEnded:a,thetaStart:o,thetaLength:l};let d=this;s=Math.floor(s),r=Math.floor(r);let c=[],h=[],u=[],p=[],x=0,g=[],m=n/2,f=0;_(),a===!1&&(e>0&&y(!0),t>0&&y(!1)),this.setIndex(c),this.setAttribute("position",new qt(h,3)),this.setAttribute("normal",new qt(u,3)),this.setAttribute("uv",new qt(p,2));function _(){let M=new L,B=new L,T=0,A=(t-e)/n;for(let H=0;H<=r;H++){let b=[],v=H/r,k=v*(t-e)+e;for(let W=0;W<=s;W++){let ie=W/s,D=ie*l+o,P=Math.sin(D),V=Math.cos(D);B.x=k*P,B.y=-v*n+m,B.z=k*V,h.push(B.x,B.y,B.z),M.set(P,A,V).normalize(),u.push(M.x,M.y,M.z),p.push(ie,1-v),b.push(x++)}g.push(b)}for(let H=0;H<s;H++)for(let b=0;b<r;b++){let v=g[b][H],k=g[b+1][H],W=g[b+1][H+1],ie=g[b][H+1];c.push(v,k,ie),c.push(k,W,ie),T+=6}d.addGroup(f,T,0),f+=T}function y(M){let B=x,T=new we,A=new L,H=0,b=M===!0?e:t,v=M===!0?1:-1;for(let W=1;W<=s;W++)h.push(0,m*v,0),u.push(0,v,0),p.push(.5,.5),x++;let k=x;for(let W=0;W<=s;W++){let D=W/s*l+o,P=Math.cos(D),V=Math.sin(D);A.x=b*V,A.y=m*v,A.z=b*P,h.push(A.x,A.y,A.z),u.push(0,v,0),T.x=P*.5+.5,T.y=V*.5*v+.5,p.push(T.x,T.y),x++}for(let W=0;W<s;W++){let ie=B+W,D=k+W;M===!0?c.push(D,D+1,ie):c.push(D+1,D,ie),H+=3}d.addGroup(f,H,M===!0?1:2),f+=H}}copy(e){return super.copy(e),this.parameters=Object.assign({},e.parameters),this}static fromJSON(e){return new i(e.radiusTop,e.radiusBottom,e.height,e.radialSegments,e.heightSegments,e.openEnded,e.thetaStart,e.thetaLength)}};var yr=class extends Un{constructor(e){super(),this.isMeshLambertMaterial=!0,this.type="MeshLambertMaterial",this.color=new Ge(16777215),this.map=null,this.lightMap=null,this.lightMapIntensity=1,this.aoMap=null,this.aoMapIntensity=1,this.emissive=new Ge(0),this.emissiveIntensity=1,this.emissiveMap=null,this.bumpMap=null,this.bumpScale=1,this.normalMap=null,this.normalMapType=Ld,this.normalScale=new we(1,1),this.displacementMap=null,this.displacementScale=1,this.displacementBias=0,this.specularMap=null,this.alphaMap=null,this.envMap=null,this.combine=ao,this.reflectivity=1,this.refractionRatio=.98,this.wireframe=!1,this.wireframeLinewidth=1,this.wireframeLinecap="round",this.wireframeLinejoin="round",this.flatShading=!1,this.fog=!0,this.setValues(e)}copy(e){return super.copy(e),this.color.copy(e.color),this.map=e.map,this.lightMap=e.lightMap,this.lightMapIntensity=e.lightMapIntensity,this.aoMap=e.aoMap,this.aoMapIntensity=e.aoMapIntensity,this.emissive.copy(e.emissive),this.emissiveMap=e.emissiveMap,this.emissiveIntensity=e.emissiveIntensity,this.bumpMap=e.bumpMap,this.bumpScale=e.bumpScale,this.normalMap=e.normalMap,this.normalMapType=e.normalMapType,this.normalScale.copy(e.normalScale),this.displacementMap=e.displacementMap,this.displacementScale=e.displacementScale,this.displacementBias=e.displacementBias,this.specularMap=e.specularMap,this.alphaMap=e.alphaMap,this.envMap=e.envMap,this.combine=e.combine,this.reflectivity=e.reflectivity,this.refractionRatio=e.refractionRatio,this.wireframe=e.wireframe,this.wireframeLinewidth=e.wireframeLinewidth,this.wireframeLinecap=e.wireframeLinecap,this.wireframeLinejoin=e.wireframeLinejoin,this.flatShading=e.flatShading,this.fog=e.fog,this}};function Ys(i,e,t){return!i||!t&&i.constructor===e?i:typeof e.BYTES_PER_ELEMENT=="number"?new e(i):Array.prototype.slice.call(i)}function C0(i){return ArrayBuffer.isView(i)&&!(i instanceof DataView)}var Gi=class{constructor(e,t,n,s){this.parameterPositions=e,this._cachedIndex=0,this.resultBuffer=s!==void 0?s:new t.constructor(n),this.sampleValues=t,this.valueSize=n,this.settings=null,this.DefaultSettings_={}}evaluate(e){let t=this.parameterPositions,n=this._cachedIndex,s=t[n],r=t[n-1];n:{e:{let a;t:{i:if(!(e<s)){for(let o=n+2;;){if(s===void 0){if(e<r)break i;return n=t.length,this._cachedIndex=n,this.copySampleValue_(n-1)}if(n===o)break;if(r=s,s=t[++n],e<s)break e}a=t.length;break t}if(!(e>=r)){let o=t[1];e<o&&(n=2,r=o);for(let l=n-2;;){if(r===void 0)return this._cachedIndex=0,this.copySampleValue_(0);if(n===l)break;if(s=r,r=t[--n-1],e>=r)break e}a=n,n=0;break t}break n}for(;n<a;){let o=n+a>>>1;e<t[o]?a=o:n=o+1}if(s=t[n],r=t[n-1],r===void 0)return this._cachedIndex=0,this.copySampleValue_(0);if(s===void 0)return n=t.length,this._cachedIndex=n,this.copySampleValue_(n-1)}this._cachedIndex=n,this.intervalChanged_(n,r,s)}return this.interpolate_(n,r,e,s)}getSettings_(){return this.settings||this.DefaultSettings_}copySampleValue_(e){let t=this.resultBuffer,n=this.sampleValues,s=this.valueSize,r=e*s;for(let a=0;a!==s;++a)t[a]=n[r+a];return t}interpolate_(){throw new Error("call to abstract method")}intervalChanged_(){}},Xa=class extends Gi{constructor(e,t,n,s){super(e,t,n,s),this._weightPrev=-0,this._offsetPrev=-0,this._weightNext=-0,this._offsetNext=-0,this.DefaultSettings_={endingStart:_l,endingEnd:_l}}intervalChanged_(e,t,n){let s=this.parameterPositions,r=e-2,a=e+1,o=s[r],l=s[a];if(o===void 0)switch(this.getSettings_().endingStart){case Ml:r=e,o=2*t-n;break;case Al:r=s.length-2,o=t+s[r]-s[r+1];break;default:r=e,o=n}if(l===void 0)switch(this.getSettings_().endingEnd){case Ml:a=e,l=2*n-t;break;case Al:a=1,l=n+s[1]-s[0];break;default:a=e-1,l=t}let d=(n-t)*.5,c=this.valueSize;this._weightPrev=d/(t-o),this._weightNext=d/(l-n),this._offsetPrev=r*c,this._offsetNext=a*c}interpolate_(e,t,n,s){let r=this.resultBuffer,a=this.sampleValues,o=this.valueSize,l=e*o,d=l-o,c=this._offsetPrev,h=this._offsetNext,u=this._weightPrev,p=this._weightNext,x=(n-t)/(s-t),g=x*x,m=g*x,f=-u*m+2*u*g-u*x,_=(1+u)*m+(-1.5-2*u)*g+(-.5+u)*x+1,y=(-1-p)*m+(1.5+p)*g+.5*x,M=p*m-p*g;for(let B=0;B!==o;++B)r[B]=f*a[c+B]+_*a[d+B]+y*a[l+B]+M*a[h+B];return r}},Ya=class extends Gi{constructor(e,t,n,s){super(e,t,n,s)}interpolate_(e,t,n,s){let r=this.resultBuffer,a=this.sampleValues,o=this.valueSize,l=e*o,d=l-o,c=(n-t)/(s-t),h=1-c;for(let u=0;u!==o;++u)r[u]=a[d+u]*h+a[l+u]*c;return r}},$a=class extends Gi{constructor(e,t,n,s){super(e,t,n,s)}interpolate_(e){return this.copySampleValue_(e-1)}},on=class{constructor(e,t,n,s){if(e===void 0)throw new Error("THREE.KeyframeTrack: track name is undefined");if(t===void 0||t.length===0)throw new Error("THREE.KeyframeTrack: no keyframes in track named "+e);this.name=e,this.times=Ys(t,this.TimeBufferType),this.values=Ys(n,this.ValueBufferType),this.setInterpolation(s||this.DefaultInterpolation)}static toJSON(e){let t=e.constructor,n;if(t.toJSON!==this.toJSON)n=t.toJSON(e);else{n={name:e.name,times:Ys(e.times,Array),values:Ys(e.values,Array)};let s=e.getInterpolation();s!==e.DefaultInterpolation&&(n.interpolation=s)}return n.type=e.ValueTypeName,n}InterpolantFactoryMethodDiscrete(e){return new $a(this.times,this.values,this.getValueSize(),e)}InterpolantFactoryMethodLinear(e){return new Ya(this.times,this.values,this.getValueSize(),e)}InterpolantFactoryMethodSmooth(e){return new Xa(this.times,this.values,this.getValueSize(),e)}setInterpolation(e){let t;switch(e){case Ks:t=this.InterpolantFactoryMethodDiscrete;break;case Js:t=this.InterpolantFactoryMethodLinear;break;case Zr:t=this.InterpolantFactoryMethodSmooth;break}if(t===void 0){let n="unsupported interpolation for "+this.ValueTypeName+" keyframe track named "+this.name;if(this.createInterpolant===void 0)if(e!==this.DefaultInterpolation)this.setInterpolation(this.DefaultInterpolation);else throw new Error(n);return console.warn("THREE.KeyframeTrack:",n),this}return this.createInterpolant=t,this}getInterpolation(){switch(this.createInterpolant){case this.InterpolantFactoryMethodDiscrete:return Ks;case this.InterpolantFactoryMethodLinear:return Js;case this.InterpolantFactoryMethodSmooth:return Zr}}getValueSize(){return this.values.length/this.times.length}shift(e){if(e!==0){let t=this.times;for(let n=0,s=t.length;n!==s;++n)t[n]+=e}return this}scale(e){if(e!==1){let t=this.times;for(let n=0,s=t.length;n!==s;++n)t[n]*=e}return this}trim(e,t){let n=this.times,s=n.length,r=0,a=s-1;for(;r!==s&&n[r]<e;)++r;for(;a!==-1&&n[a]>t;)--a;if(++a,r!==0||a!==s){r>=a&&(a=Math.max(a,1),r=a-1);let o=this.getValueSize();this.times=n.slice(r,a),this.values=this.values.slice(r*o,a*o)}return this}validate(){let e=!0,t=this.getValueSize();t-Math.floor(t)!==0&&(console.error("THREE.KeyframeTrack: Invalid value size in track.",this),e=!1);let n=this.times,s=this.values,r=n.length;r===0&&(console.error("THREE.KeyframeTrack: Track is empty.",this),e=!1);let a=null;for(let o=0;o!==r;o++){let l=n[o];if(typeof l=="number"&&isNaN(l)){console.error("THREE.KeyframeTrack: Time is not a valid number.",this,o,l),e=!1;break}if(a!==null&&a>l){console.error("THREE.KeyframeTrack: Out of order keys.",this,o,l,a),e=!1;break}a=l}if(s!==void 0&&C0(s))for(let o=0,l=s.length;o!==l;++o){let d=s[o];if(isNaN(d)){console.error("THREE.KeyframeTrack: Value is not a valid number.",this,o,d),e=!1;break}}return e}optimize(){let e=this.times.slice(),t=this.values.slice(),n=this.getValueSize(),s=this.getInterpolation()===Zr,r=e.length-1,a=1;for(let o=1;o<r;++o){let l=!1,d=e[o],c=e[o+1];if(d!==c&&(o!==1||d!==e[0]))if(s)l=!0;else{let h=o*n,u=h-n,p=h+n;for(let x=0;x!==n;++x){let g=t[h+x];if(g!==t[u+x]||g!==t[p+x]){l=!0;break}}}if(l){if(o!==a){e[a]=e[o];let h=o*n,u=a*n;for(let p=0;p!==n;++p)t[u+p]=t[h+p]}++a}}if(r>0){e[a]=e[r];for(let o=r*n,l=a*n,d=0;d!==n;++d)t[l+d]=t[o+d];++a}return a!==e.length?(this.times=e.slice(0,a),this.values=t.slice(0,a*n)):(this.times=e,this.values=t),this}clone(){let e=this.times.slice(),t=this.values.slice(),n=this.constructor,s=new n(this.name,e,t);return s.createInterpolant=this.createInterpolant,s}};on.prototype.TimeBufferType=Float32Array;on.prototype.ValueBufferType=Float32Array;on.prototype.DefaultInterpolation=Js;var ei=class extends on{};ei.prototype.ValueTypeName="bool";ei.prototype.ValueBufferType=Array;ei.prototype.DefaultInterpolation=Ks;ei.prototype.InterpolantFactoryMethodLinear=void 0;ei.prototype.InterpolantFactoryMethodSmooth=void 0;var ja=class extends on{};ja.prototype.ValueTypeName="color";var Ka=class extends on{};Ka.prototype.ValueTypeName="number";var Ja=class extends Gi{constructor(e,t,n,s){super(e,t,n,s)}interpolate_(e,t,n,s){let r=this.resultBuffer,a=this.sampleValues,o=this.valueSize,l=(n-t)/(s-t),d=e*o;for(let c=d+o;d!==c;d+=4)Mt.slerpFlat(r,0,a,d-o,a,d,l);return r}},cs=class extends on{InterpolantFactoryMethodLinear(e){return new Ja(this.times,this.values,this.getValueSize(),e)}};cs.prototype.ValueTypeName="quaternion";cs.prototype.DefaultInterpolation=Js;cs.prototype.InterpolantFactoryMethodSmooth=void 0;var ti=class extends on{};ti.prototype.ValueTypeName="string";ti.prototype.ValueBufferType=Array;ti.prototype.DefaultInterpolation=Ks;ti.prototype.InterpolantFactoryMethodLinear=void 0;ti.prototype.InterpolantFactoryMethodSmooth=void 0;var Za=class extends on{};Za.prototype.ValueTypeName="vector";var Qa=class{constructor(e,t,n){let s=this,r=!1,a=0,o=0,l,d=[];this.onStart=void 0,this.onLoad=e,this.onProgress=t,this.onError=n,this.itemStart=function(c){o++,r===!1&&s.onStart!==void 0&&s.onStart(c,a,o),r=!0},this.itemEnd=function(c){a++,s.onProgress!==void 0&&s.onProgress(c,a,o),a===o&&(r=!1,s.onLoad!==void 0&&s.onLoad())},this.itemError=function(c){s.onError!==void 0&&s.onError(c)},this.resolveURL=function(c){return l?l(c):c},this.setURLModifier=function(c){return l=c,this},this.addHandler=function(c,h){return d.push(c,h),this},this.removeHandler=function(c){let h=d.indexOf(c);return h!==-1&&d.splice(h,2),this},this.getHandler=function(c){for(let h=0,u=d.length;h<u;h+=2){let p=d[h],x=d[h+1];if(p.global&&(p.lastIndex=0),p.test(c))return x}return null}}},E0=new Qa,eo=class{constructor(e){this.manager=e!==void 0?e:E0,this.crossOrigin="anonymous",this.withCredentials=!1,this.path="",this.resourcePath="",this.requestHeader={}}load(){}loadAsync(e,t){let n=this;return new Promise(function(s,r){n.load(e,s,t,r)})}parse(){}setCrossOrigin(e){return this.crossOrigin=e,this}setWithCredentials(e){return this.withCredentials=e,this}setPath(e){return this.path=e,this}setResourcePath(e){return this.resourcePath=e,this}setRequestHeader(e){return this.requestHeader=e,this}};eo.DEFAULT_MATERIAL_NAME="__DEFAULT";var Sr=class extends Pt{constructor(e,t=1){super(),this.isLight=!0,this.type="Light",this.color=new Ge(e),this.intensity=t}dispose(){}copy(e,t){return super.copy(e,t),this.color.copy(e.color),this.intensity=e.intensity,this}toJSON(e){let t=super.toJSON(e);return t.object.color=this.color.getHex(),t.object.intensity=this.intensity,this.groundColor!==void 0&&(t.object.groundColor=this.groundColor.getHex()),this.distance!==void 0&&(t.object.distance=this.distance),this.angle!==void 0&&(t.object.angle=this.angle),this.decay!==void 0&&(t.object.decay=this.decay),this.penumbra!==void 0&&(t.object.penumbra=this.penumbra),this.shadow!==void 0&&(t.object.shadow=this.shadow.toJSON()),t}};var Ea=new Ke,Sd=new L,bd=new L,to=class{constructor(e){this.camera=e,this.bias=0,this.normalBias=0,this.radius=1,this.blurSamples=8,this.mapSize=new we(512,512),this.map=null,this.mapPass=null,this.matrix=new Ke,this.autoUpdate=!0,this.needsUpdate=!1,this._frustum=new as,this._frameExtents=new we(1,1),this._viewportCount=1,this._viewports=[new St(0,0,1,1)]}getViewportCount(){return this._viewportCount}getFrustum(){return this._frustum}updateMatrices(e){let t=this.camera,n=this.matrix;Sd.setFromMatrixPosition(e.matrixWorld),t.position.copy(Sd),bd.setFromMatrixPosition(e.target.matrixWorld),t.lookAt(bd),t.updateMatrixWorld(),Ea.multiplyMatrices(t.projectionMatrix,t.matrixWorldInverse),this._frustum.setFromProjectionMatrix(Ea),n.set(.5,0,0,.5,0,.5,0,.5,0,0,.5,.5,0,0,0,1),n.multiply(Ea)}getViewport(e){return this._viewports[e]}getFrameExtents(){return this._frameExtents}dispose(){this.map&&this.map.dispose(),this.mapPass&&this.mapPass.dispose()}copy(e){return this.camera=e.camera.clone(),this.bias=e.bias,this.radius=e.radius,this.mapSize.copy(e.mapSize),this}clone(){return new this.constructor().copy(this)}toJSON(){let e={};return this.bias!==0&&(e.bias=this.bias),this.normalBias!==0&&(e.normalBias=this.normalBias),this.radius!==1&&(e.radius=this.radius),(this.mapSize.x!==512||this.mapSize.y!==512)&&(e.mapSize=this.mapSize.toArray()),e.camera=this.camera.toJSON(!1).object,delete e.camera.matrix,e}};var no=class extends to{constructor(){super(new Hi(-5,5,5,-5,.5,500)),this.isDirectionalLightShadow=!0}},br=class extends Sr{constructor(e,t){super(e,t),this.isDirectionalLight=!0,this.type="DirectionalLight",this.position.copy(Pt.DEFAULT_UP),this.updateMatrix(),this.target=new Pt,this.shadow=new no}dispose(){this.shadow.dispose()}copy(e){return super.copy(e),this.target=e.target.clone(),this.shadow=e.shadow.clone(),this}},Cr=class extends Sr{constructor(e,t){super(e,t),this.isAmbientLight=!0,this.type="AmbientLight"}};var po="\\[\\]\\.:\\/",v0=new RegExp("["+po+"]","g"),fo="[^"+po+"]",_0="[^"+po.replace("\\.","")+"]",M0=/((?:WC+[\/:])*)/.source.replace("WC",fo),A0=/(WCOD+)?/.source.replace("WCOD",_0),w0=/(?:\.(WC+)(?:\[(.+)\])?)?/.source.replace("WC",fo),T0=/\.(WC+)(?:\[(.+)\])?/.source.replace("WC",fo),R0=new RegExp("^"+M0+A0+w0+T0+"$"),B0=["material","materials","bones","map"],io=class{constructor(e,t,n){let s=n||it.parseTrackName(t);this._targetGroup=e,this._bindings=e.subscribe_(t,s)}getValue(e,t){this.bind();let n=this._targetGroup.nCachedObjects_,s=this._bindings[n];s!==void 0&&s.getValue(e,t)}setValue(e,t){let n=this._bindings;for(let s=this._targetGroup.nCachedObjects_,r=n.length;s!==r;++s)n[s].setValue(e,t)}bind(){let e=this._bindings;for(let t=this._targetGroup.nCachedObjects_,n=e.length;t!==n;++t)e[t].bind()}unbind(){let e=this._bindings;for(let t=this._targetGroup.nCachedObjects_,n=e.length;t!==n;++t)e[t].unbind()}},it=class i{constructor(e,t,n){this.path=t,this.parsedPath=n||i.parseTrackName(t),this.node=i.findNode(e,this.parsedPath.nodeName),this.rootNode=e,this.getValue=this._getValue_unbound,this.setValue=this._setValue_unbound}static create(e,t,n){return e&&e.isAnimationObjectGroup?new i.Composite(e,t,n):new i(e,t,n)}static sanitizeNodeName(e){return e.replace(/\s/g,"_").replace(v0,"")}static parseTrackName(e){let t=R0.exec(e);if(t===null)throw new Error("PropertyBinding: Cannot parse trackName: "+e);let n={nodeName:t[2],objectName:t[3],objectIndex:t[4],propertyName:t[5],propertyIndex:t[6]},s=n.nodeName&&n.nodeName.lastIndexOf(".");if(s!==void 0&&s!==-1){let r=n.nodeName.substring(s+1);B0.indexOf(r)!==-1&&(n.nodeName=n.nodeName.substring(0,s),n.objectName=r)}if(n.propertyName===null||n.propertyName.length===0)throw new Error("PropertyBinding: can not parse propertyName from trackName: "+e);return n}static findNode(e,t){if(t===void 0||t===""||t==="."||t===-1||t===e.name||t===e.uuid)return e;if(e.skeleton){let n=e.skeleton.getBoneByName(t);if(n!==void 0)return n}if(e.children){let n=function(r){for(let a=0;a<r.length;a++){let o=r[a];if(o.name===t||o.uuid===t)return o;let l=n(o.children);if(l)return l}return null},s=n(e.children);if(s)return s}return null}_getValue_unavailable(){}_setValue_unavailable(){}_getValue_direct(e,t){e[t]=this.targetObject[this.propertyName]}_getValue_array(e,t){let n=this.resolvedProperty;for(let s=0,r=n.length;s!==r;++s)e[t++]=n[s]}_getValue_arrayElement(e,t){e[t]=this.resolvedProperty[this.propertyIndex]}_getValue_toArray(e,t){this.resolvedProperty.toArray(e,t)}_setValue_direct(e,t){this.targetObject[this.propertyName]=e[t]}_setValue_direct_setNeedsUpdate(e,t){this.targetObject[this.propertyName]=e[t],this.targetObject.needsUpdate=!0}_setValue_direct_setMatrixWorldNeedsUpdate(e,t){this.targetObject[this.propertyName]=e[t],this.targetObject.matrixWorldNeedsUpdate=!0}_setValue_array(e,t){let n=this.resolvedProperty;for(let s=0,r=n.length;s!==r;++s)n[s]=e[t++]}_setValue_array_setNeedsUpdate(e,t){let n=this.resolvedProperty;for(let s=0,r=n.length;s!==r;++s)n[s]=e[t++];this.targetObject.needsUpdate=!0}_setValue_array_setMatrixWorldNeedsUpdate(e,t){let n=this.resolvedProperty;for(let s=0,r=n.length;s!==r;++s)n[s]=e[t++];this.targetObject.matrixWorldNeedsUpdate=!0}_setValue_arrayElement(e,t){this.resolvedProperty[this.propertyIndex]=e[t]}_setValue_arrayElement_setNeedsUpdate(e,t){this.resolvedProperty[this.propertyIndex]=e[t],this.targetObject.needsUpdate=!0}_setValue_arrayElement_setMatrixWorldNeedsUpdate(e,t){this.resolvedProperty[this.propertyIndex]=e[t],this.targetObject.matrixWorldNeedsUpdate=!0}_setValue_fromArray(e,t){this.resolvedProperty.fromArray(e,t)}_setValue_fromArray_setNeedsUpdate(e,t){this.resolvedProperty.fromArray(e,t),this.targetObject.needsUpdate=!0}_setValue_fromArray_setMatrixWorldNeedsUpdate(e,t){this.resolvedProperty.fromArray(e,t),this.targetObject.matrixWorldNeedsUpdate=!0}_getValue_unbound(e,t){this.bind(),this.getValue(e,t)}_setValue_unbound(e,t){this.bind(),this.setValue(e,t)}bind(){let e=this.node,t=this.parsedPath,n=t.objectName,s=t.propertyName,r=t.propertyIndex;if(e||(e=i.findNode(this.rootNode,t.nodeName),this.node=e),this.getValue=this._getValue_unavailable,this.setValue=this._setValue_unavailable,!e){console.warn("THREE.PropertyBinding: No target node found for track: "+this.path+".");return}if(n){let d=t.objectIndex;switch(n){case"materials":if(!e.material){console.error("THREE.PropertyBinding: Can not bind to material as node does not have a material.",this);return}if(!e.material.materials){console.error("THREE.PropertyBinding: Can not bind to material.materials as node.material does not have a materials array.",this);return}e=e.material.materials;break;case"bones":if(!e.skeleton){console.error("THREE.PropertyBinding: Can not bind to bones as node does not have a skeleton.",this);return}e=e.skeleton.bones;for(let c=0;c<e.length;c++)if(e[c].name===d){d=c;break}break;case"map":if("map"in e){e=e.map;break}if(!e.material){console.error("THREE.PropertyBinding: Can not bind to material as node does not have a material.",this);return}if(!e.material.map){console.error("THREE.PropertyBinding: Can not bind to material.map as node.material does not have a map.",this);return}e=e.material.map;break;default:if(e[n]===void 0){console.error("THREE.PropertyBinding: Can not bind to objectName of node undefined.",this);return}e=e[n]}if(d!==void 0){if(e[d]===void 0){console.error("THREE.PropertyBinding: Trying to bind to objectIndex of objectName, but is undefined.",this,e);return}e=e[d]}}let a=e[s];if(a===void 0){let d=t.nodeName;console.error("THREE.PropertyBinding: Trying to update property for track: "+d+"."+s+" but it wasn't found.",e);return}let o=this.Versioning.None;this.targetObject=e,e.needsUpdate!==void 0?o=this.Versioning.NeedsUpdate:e.matrixWorldNeedsUpdate!==void 0&&(o=this.Versioning.MatrixWorldNeedsUpdate);let l=this.BindingType.Direct;if(r!==void 0){if(s==="morphTargetInfluences"){if(!e.geometry){console.error("THREE.PropertyBinding: Can not bind to morphTargetInfluences because node does not have a geometry.",this);return}if(!e.geometry.morphAttributes){console.error("THREE.PropertyBinding: Can not bind to morphTargetInfluences because node does not have a geometry.morphAttributes.",this);return}e.morphTargetDictionary[r]!==void 0&&(r=e.morphTargetDictionary[r])}l=this.BindingType.ArrayElement,this.resolvedProperty=a,this.propertyIndex=r}else a.fromArray!==void 0&&a.toArray!==void 0?(l=this.BindingType.HasFromToArray,this.resolvedProperty=a):Array.isArray(a)?(l=this.BindingType.EntireArray,this.resolvedProperty=a):this.propertyName=s;this.getValue=this.GetterByBindingType[l],this.setValue=this.SetterByBindingTypeAndVersioning[l][o]}unbind(){this.node=null,this.getValue=this._getValue_unbound,this.setValue=this._setValue_unbound}};it.Composite=io;it.prototype.BindingType={Direct:0,EntireArray:1,ArrayElement:2,HasFromToArray:3};it.prototype.Versioning={None:0,NeedsUpdate:1,MatrixWorldNeedsUpdate:2};it.prototype.GetterByBindingType=[it.prototype._getValue_direct,it.prototype._getValue_array,it.prototype._getValue_arrayElement,it.prototype._getValue_toArray];it.prototype.SetterByBindingTypeAndVersioning=[[it.prototype._setValue_direct,it.prototype._setValue_direct_setNeedsUpdate,it.prototype._setValue_direct_setMatrixWorldNeedsUpdate],[it.prototype._setValue_array,it.prototype._setValue_array_setNeedsUpdate,it.prototype._setValue_array_setMatrixWorldNeedsUpdate],[it.prototype._setValue_arrayElement,it.prototype._setValue_arrayElement_setNeedsUpdate,it.prototype._setValue_arrayElement_setMatrixWorldNeedsUpdate],[it.prototype._setValue_fromArray,it.prototype._setValue_fromArray_setNeedsUpdate,it.prototype._setValue_fromArray_setMatrixWorldNeedsUpdate]];var Iy=new Float32Array(1);var Er=class{constructor(e,t,n=0,s=1/0){this.ray=new Qn(e,t),this.near=n,this.far=s,this.camera=null,this.layers=new ss,this.params={Mesh:{},Line:{threshold:1},LOD:{},Points:{threshold:1},Sprite:{}}}set(e,t){this.ray.set(e,t)}setFromCamera(e,t){t.isPerspectiveCamera?(this.ray.origin.setFromMatrixPosition(t.matrixWorld),this.ray.direction.set(e.x,e.y,.5).unproject(t).sub(this.ray.origin).normalize(),this.camera=t):t.isOrthographicCamera?(this.ray.origin.set(e.x,e.y,(t.near+t.far)/(t.near-t.far)).unproject(t),this.ray.direction.set(0,0,-1).transformDirection(t.matrixWorld),this.camera=t):console.error("THREE.Raycaster: Unsupported camera type: "+t.type)}intersectObject(e,t=!0,n=[]){return so(e,this,n,t),n.sort(Cd),n}intersectObjects(e,t=!0,n=[]){for(let s=0,r=e.length;s<r;s++)so(e[s],this,n,t);return n.sort(Cd),n}};function Cd(i,e){return i.distance-e.distance}function so(i,e,t,n){if(i.layers.test(e.layers)&&i.raycast(e,t),n===!0){let s=i.children;for(let r=0,a=s.length;r<a;r++)so(s[r],e,t,!0)}}var us=class{constructor(e=1,t=0,n=0){return this.radius=e,this.phi=t,this.theta=n,this}set(e,t,n){return this.radius=e,this.phi=t,this.theta=n,this}copy(e){return this.radius=e.radius,this.phi=e.phi,this.theta=e.theta,this}makeSafe(){return this.phi=Math.max(1e-6,Math.min(Math.PI-1e-6,this.phi)),this}setFromVector3(e){return this.setFromCartesianCoords(e.x,e.y,e.z)}setFromCartesianCoords(e,t,n){return this.radius=Math.sqrt(e*e+t*t+n*n),this.radius===0?(this.theta=0,this.phi=0):(this.theta=Math.atan2(e,n),this.phi=Math.acos(_t(t/this.radius,-1,1))),this}clone(){return new this.constructor().copy(this)}};typeof __THREE_DEVTOOLS__<"u"&&__THREE_DEVTOOLS__.dispatchEvent(new CustomEvent("register",{detail:{revision:ro}}));typeof window<"u"&&(window.__THREE__?console.warn("WARNING: Multiple instances of Three.js being imported."):window.__THREE__=ro);var Wd={type:"change"},mo={type:"start"},qd={type:"end"},wr=new Qn,Xd=new tn,D0=Math.cos(70*Pd.DEG2RAD),Tr=class extends un{constructor(e,t){super(),this.object=e,this.domElement=t,this.domElement.style.touchAction="none",this.enabled=!0,this.target=new L,this.cursor=new L,this.minDistance=0,this.maxDistance=1/0,this.minZoom=0,this.maxZoom=1/0,this.minTargetRadius=0,this.maxTargetRadius=1/0,this.minPolarAngle=0,this.maxPolarAngle=Math.PI,this.minAzimuthAngle=-1/0,this.maxAzimuthAngle=1/0,this.enableDamping=!1,this.dampingFactor=.05,this.enableZoom=!0,this.zoomSpeed=1,this.enableRotate=!0,this.rotateSpeed=1,this.enablePan=!0,this.panSpeed=1,this.screenSpacePanning=!0,this.keyPanSpeed=7,this.zoomToCursor=!1,this.autoRotate=!1,this.autoRotateSpeed=2,this.keys={LEFT:"ArrowLeft",UP:"ArrowUp",RIGHT:"ArrowRight",BOTTOM:"ArrowDown"},this.mouseButtons={LEFT:ni.ROTATE,MIDDLE:ni.DOLLY,RIGHT:ni.PAN},this.touches={ONE:ii.ROTATE,TWO:ii.DOLLY_PAN},this.target0=this.target.clone(),this.position0=this.object.position.clone(),this.zoom0=this.object.zoom,this._domElementKeyEvents=null,this.getPolarAngle=function(){return o.phi},this.getAzimuthalAngle=function(){return o.theta},this.getDistance=function(){return this.object.position.distanceTo(this.target)},this.listenToKeyEvents=function(w){w.addEventListener("keydown",Q),this._domElementKeyEvents=w},this.stopListenToKeyEvents=function(){this._domElementKeyEvents.removeEventListener("keydown",Q),this._domElementKeyEvents=null},this.saveState=function(){n.target0.copy(n.target),n.position0.copy(n.object.position),n.zoom0=n.object.zoom},this.reset=function(){n.target.copy(n.target0),n.object.position.copy(n.position0),n.object.zoom=n.zoom0,n.object.updateProjectionMatrix(),n.dispatchEvent(Wd),n.update(),r=s.NONE},this.update=function(){let w=new L,$=new Mt().setFromUnitVectors(e.up,new L(0,1,0)),oe=$.clone().invert(),ne=new L,ye=new Mt,ze=new L,Xe=2*Math.PI;return function(ae=null){let R=n.object.position;w.copy(R).sub(n.target),w.applyQuaternion($),o.setFromVector3(w),n.autoRotate&&r===s.NONE&&k(b(ae)),n.enableDamping?(o.theta+=l.theta*n.dampingFactor,o.phi+=l.phi*n.dampingFactor):(o.theta+=l.theta,o.phi+=l.phi);let se=n.minAzimuthAngle,re=n.maxAzimuthAngle;isFinite(se)&&isFinite(re)&&(se<-Math.PI?se+=Xe:se>Math.PI&&(se-=Xe),re<-Math.PI?re+=Xe:re>Math.PI&&(re-=Xe),se<=re?o.theta=Math.max(se,Math.min(re,o.theta)):o.theta=o.theta>(se+re)/2?Math.max(se,o.theta):Math.min(re,o.theta)),o.phi=Math.max(n.minPolarAngle,Math.min(n.maxPolarAngle,o.phi)),o.makeSafe(),n.enableDamping===!0?n.target.addScaledVector(c,n.dampingFactor):n.target.add(c),n.target.sub(n.cursor),n.target.clampLength(n.minTargetRadius,n.maxTargetRadius),n.target.add(n.cursor),n.zoomToCursor&&T||n.object.isOrthographicCamera?o.radius=q(o.radius):o.radius=q(o.radius*d),w.setFromSpherical(o),w.applyQuaternion(oe),R.copy(n.target).add(w),n.object.lookAt(n.target),n.enableDamping===!0?(l.theta*=1-n.dampingFactor,l.phi*=1-n.dampingFactor,c.multiplyScalar(1-n.dampingFactor)):(l.set(0,0,0),c.set(0,0,0));let ve=!1;if(n.zoomToCursor&&T){let be=null;if(n.object.isPerspectiveCamera){let Ye=w.length();be=q(Ye*d);let $e=Ye-be;n.object.position.addScaledVector(M,$e),n.object.updateMatrixWorld()}else if(n.object.isOrthographicCamera){let Ye=new L(B.x,B.y,0);Ye.unproject(n.object),n.object.zoom=Math.max(n.minZoom,Math.min(n.maxZoom,n.object.zoom/d)),n.object.updateProjectionMatrix(),ve=!0;let $e=new L(B.x,B.y,0);$e.unproject(n.object),n.object.position.sub($e).add(Ye),n.object.updateMatrixWorld(),be=w.length()}else console.warn("WARNING: OrbitControls.js encountered an unknown camera type - zoom to cursor disabled."),n.zoomToCursor=!1;be!==null&&(this.screenSpacePanning?n.target.set(0,0,-1).transformDirection(n.object.matrix).multiplyScalar(be).add(n.object.position):(wr.origin.copy(n.object.position),wr.direction.set(0,0,-1).transformDirection(n.object.matrix),Math.abs(n.object.up.dot(wr.direction))<D0?e.lookAt(n.target):(Xd.setFromNormalAndCoplanarPoint(n.object.up,n.target),wr.intersectPlane(Xd,n.target))))}else n.object.isOrthographicCamera&&(n.object.zoom=Math.max(n.minZoom,Math.min(n.maxZoom,n.object.zoom/d)),n.object.updateProjectionMatrix(),ve=!0);return d=1,T=!1,ve||ne.distanceToSquared(n.object.position)>a||8*(1-ye.dot(n.object.quaternion))>a||ze.distanceToSquared(n.target)>0?(n.dispatchEvent(Wd),ne.copy(n.object.position),ye.copy(n.object.quaternion),ze.copy(n.target),!0):!1}}(),this.dispose=function(){n.domElement.removeEventListener("contextmenu",fe),n.domElement.removeEventListener("pointerdown",Ie),n.domElement.removeEventListener("pointercancel",S),n.domElement.removeEventListener("wheel",J),n.domElement.removeEventListener("pointermove",E),n.domElement.removeEventListener("pointerup",S),n._domElementKeyEvents!==null&&(n._domElementKeyEvents.removeEventListener("keydown",Q),n._domElementKeyEvents=null)};let n=this,s={NONE:-1,ROTATE:0,DOLLY:1,PAN:2,TOUCH_ROTATE:3,TOUCH_PAN:4,TOUCH_DOLLY_PAN:5,TOUCH_DOLLY_ROTATE:6},r=s.NONE,a=1e-6,o=new us,l=new us,d=1,c=new L,h=new we,u=new we,p=new we,x=new we,g=new we,m=new we,f=new we,_=new we,y=new we,M=new L,B=new we,T=!1,A=[],H={};function b(w){return w!==null?2*Math.PI/60*n.autoRotateSpeed*w:2*Math.PI/60/60*n.autoRotateSpeed}function v(w){let $=Math.abs(w)/(100*(window.devicePixelRatio|0));return Math.pow(.95,n.zoomSpeed*$)}function k(w){l.theta-=w}function W(w){l.phi-=w}let ie=function(){let w=new L;return function(oe,ne){w.setFromMatrixColumn(ne,0),w.multiplyScalar(-oe),c.add(w)}}(),D=function(){let w=new L;return function(oe,ne){n.screenSpacePanning===!0?w.setFromMatrixColumn(ne,1):(w.setFromMatrixColumn(ne,0),w.crossVectors(n.object.up,w)),w.multiplyScalar(oe),c.add(w)}}(),P=function(){let w=new L;return function(oe,ne){let ye=n.domElement;if(n.object.isPerspectiveCamera){let ze=n.object.position;w.copy(ze).sub(n.target);let Xe=w.length();Xe*=Math.tan(n.object.fov/2*Math.PI/180),ie(2*oe*Xe/ye.clientHeight,n.object.matrix),D(2*ne*Xe/ye.clientHeight,n.object.matrix)}else n.object.isOrthographicCamera?(ie(oe*(n.object.right-n.object.left)/n.object.zoom/ye.clientWidth,n.object.matrix),D(ne*(n.object.top-n.object.bottom)/n.object.zoom/ye.clientHeight,n.object.matrix)):(console.warn("WARNING: OrbitControls.js encountered an unknown camera type - pan disabled."),n.enablePan=!1)}}();function V(w){n.object.isPerspectiveCamera||n.object.isOrthographicCamera?d/=w:(console.warn("WARNING: OrbitControls.js encountered an unknown camera type - dolly/zoom disabled."),n.enableZoom=!1)}function Y(w){n.object.isPerspectiveCamera||n.object.isOrthographicCamera?d*=w:(console.warn("WARNING: OrbitControls.js encountered an unknown camera type - dolly/zoom disabled."),n.enableZoom=!1)}function X(w,$){if(!n.zoomToCursor)return;T=!0;let oe=n.domElement.getBoundingClientRect(),ne=w-oe.left,ye=$-oe.top,ze=oe.width,Xe=oe.height;B.x=ne/ze*2-1,B.y=-(ye/Xe)*2+1,M.set(B.x,B.y,1).unproject(n.object).sub(n.object.position).normalize()}function q(w){return Math.max(n.minDistance,Math.min(n.maxDistance,w))}function Z(w){h.set(w.clientX,w.clientY)}function te(w){X(w.clientX,w.clientX),f.set(w.clientX,w.clientY)}function he(w){x.set(w.clientX,w.clientY)}function z(w){u.set(w.clientX,w.clientY),p.subVectors(u,h).multiplyScalar(n.rotateSpeed);let $=n.domElement;k(2*Math.PI*p.x/$.clientHeight),W(2*Math.PI*p.y/$.clientHeight),h.copy(u),n.update()}function j(w){_.set(w.clientX,w.clientY),y.subVectors(_,f),y.y>0?V(v(y.y)):y.y<0&&Y(v(y.y)),f.copy(_),n.update()}function ue(w){g.set(w.clientX,w.clientY),m.subVectors(g,x).multiplyScalar(n.panSpeed),P(m.x,m.y),x.copy(g),n.update()}function Se(w){X(w.clientX,w.clientY),w.deltaY<0?Y(v(w.deltaY)):w.deltaY>0&&V(v(w.deltaY)),n.update()}function ge(w){let $=!1;switch(w.code){case n.keys.UP:w.ctrlKey||w.metaKey||w.shiftKey?W(2*Math.PI*n.rotateSpeed/n.domElement.clientHeight):P(0,n.keyPanSpeed),$=!0;break;case n.keys.BOTTOM:w.ctrlKey||w.metaKey||w.shiftKey?W(-2*Math.PI*n.rotateSpeed/n.domElement.clientHeight):P(0,-n.keyPanSpeed),$=!0;break;case n.keys.LEFT:w.ctrlKey||w.metaKey||w.shiftKey?k(2*Math.PI*n.rotateSpeed/n.domElement.clientHeight):P(n.keyPanSpeed,0),$=!0;break;case n.keys.RIGHT:w.ctrlKey||w.metaKey||w.shiftKey?k(-2*Math.PI*n.rotateSpeed/n.domElement.clientHeight):P(-n.keyPanSpeed,0),$=!0;break}$&&(w.preventDefault(),n.update())}function De(w){if(A.length===1)h.set(w.pageX,w.pageY);else{let $=qe(w),oe=.5*(w.pageX+$.x),ne=.5*(w.pageY+$.y);h.set(oe,ne)}}function Le(w){if(A.length===1)x.set(w.pageX,w.pageY);else{let $=qe(w),oe=.5*(w.pageX+$.x),ne=.5*(w.pageY+$.y);x.set(oe,ne)}}function _e(w){let $=qe(w),oe=w.pageX-$.x,ne=w.pageY-$.y,ye=Math.sqrt(oe*oe+ne*ne);f.set(0,ye)}function We(w){n.enableZoom&&_e(w),n.enablePan&&Le(w)}function F(w){n.enableZoom&&_e(w),n.enableRotate&&De(w)}function pt(w){if(A.length==1)u.set(w.pageX,w.pageY);else{let oe=qe(w),ne=.5*(w.pageX+oe.x),ye=.5*(w.pageY+oe.y);u.set(ne,ye)}p.subVectors(u,h).multiplyScalar(n.rotateSpeed);let $=n.domElement;k(2*Math.PI*p.x/$.clientHeight),W(2*Math.PI*p.y/$.clientHeight),h.copy(u)}function Ee(w){if(A.length===1)g.set(w.pageX,w.pageY);else{let $=qe(w),oe=.5*(w.pageX+$.x),ne=.5*(w.pageY+$.y);g.set(oe,ne)}m.subVectors(g,x).multiplyScalar(n.panSpeed),P(m.x,m.y),x.copy(g)}function Te(w){let $=qe(w),oe=w.pageX-$.x,ne=w.pageY-$.y,ye=Math.sqrt(oe*oe+ne*ne);_.set(0,ye),y.set(0,Math.pow(_.y/f.y,n.zoomSpeed)),V(y.y),f.copy(_);let ze=(w.pageX+$.x)*.5,Xe=(w.pageY+$.y)*.5;X(ze,Xe)}function me(w){n.enableZoom&&Te(w),n.enablePan&&Ee(w)}function Qe(w){n.enableZoom&&Te(w),n.enableRotate&&pt(w)}function Ie(w){n.enabled!==!1&&(A.length===0&&(n.domElement.setPointerCapture(w.pointerId),n.domElement.addEventListener("pointermove",E),n.domElement.addEventListener("pointerup",S)),Me(w),w.pointerType==="touch"?xe(w):N(w))}function E(w){n.enabled!==!1&&(w.pointerType==="touch"?ce(w):ee(w))}function S(w){Fe(w),A.length===0&&(n.domElement.releasePointerCapture(w.pointerId),n.domElement.removeEventListener("pointermove",E),n.domElement.removeEventListener("pointerup",S)),n.dispatchEvent(qd),r=s.NONE}function N(w){let $;switch(w.button){case 0:$=n.mouseButtons.LEFT;break;case 1:$=n.mouseButtons.MIDDLE;break;case 2:$=n.mouseButtons.RIGHT;break;default:$=-1}switch($){case ni.DOLLY:if(n.enableZoom===!1)return;te(w),r=s.DOLLY;break;case ni.ROTATE:if(w.ctrlKey||w.metaKey||w.shiftKey){if(n.enablePan===!1)return;he(w),r=s.PAN}else{if(n.enableRotate===!1)return;Z(w),r=s.ROTATE}break;case ni.PAN:if(w.ctrlKey||w.metaKey||w.shiftKey){if(n.enableRotate===!1)return;Z(w),r=s.ROTATE}else{if(n.enablePan===!1)return;he(w),r=s.PAN}break;default:r=s.NONE}r!==s.NONE&&n.dispatchEvent(mo)}function ee(w){switch(r){case s.ROTATE:if(n.enableRotate===!1)return;z(w);break;case s.DOLLY:if(n.enableZoom===!1)return;j(w);break;case s.PAN:if(n.enablePan===!1)return;ue(w);break}}function J(w){n.enabled===!1||n.enableZoom===!1||r!==s.NONE||(w.preventDefault(),n.dispatchEvent(mo),Se(w),n.dispatchEvent(qd))}function Q(w){n.enabled===!1||n.enablePan===!1||ge(w)}function xe(w){switch(K(w),A.length){case 1:switch(n.touches.ONE){case ii.ROTATE:if(n.enableRotate===!1)return;De(w),r=s.TOUCH_ROTATE;break;case ii.PAN:if(n.enablePan===!1)return;Le(w),r=s.TOUCH_PAN;break;default:r=s.NONE}break;case 2:switch(n.touches.TWO){case ii.DOLLY_PAN:if(n.enableZoom===!1&&n.enablePan===!1)return;We(w),r=s.TOUCH_DOLLY_PAN;break;case ii.DOLLY_ROTATE:if(n.enableZoom===!1&&n.enableRotate===!1)return;F(w),r=s.TOUCH_DOLLY_ROTATE;break;default:r=s.NONE}break;default:r=s.NONE}r!==s.NONE&&n.dispatchEvent(mo)}function ce(w){switch(K(w),r){case s.TOUCH_ROTATE:if(n.enableRotate===!1)return;pt(w),n.update();break;case s.TOUCH_PAN:if(n.enablePan===!1)return;Ee(w),n.update();break;case s.TOUCH_DOLLY_PAN:if(n.enableZoom===!1&&n.enablePan===!1)return;me(w),n.update();break;case s.TOUCH_DOLLY_ROTATE:if(n.enableZoom===!1&&n.enableRotate===!1)return;Qe(w),n.update();break;default:r=s.NONE}}function fe(w){n.enabled!==!1&&w.preventDefault()}function Me(w){A.push(w.pointerId)}function Fe(w){delete H[w.pointerId];for(let $=0;$<A.length;$++)if(A[$]==w.pointerId){A.splice($,1);return}}function K(w){let $=H[w.pointerId];$===void 0&&($=new we,H[w.pointerId]=$),$.set(w.pageX,w.pageY)}function qe(w){let $=w.pointerId===A[0]?A[1]:A[0];return H[$]}n.domElement.addEventListener("contextmenu",fe),n.domElement.addEventListener("pointerdown",Ie),n.domElement.addEventListener("pointercancel",S),n.domElement.addEventListener("wheel",J,{passive:!1}),this.update()}};var L0=new Uint8Array([119,101,98,122,101,110,35,64,33,48,49,119,101,98,122,101,110,35,64,33,48,49,119,101,98,122,101,110,35,64,33,48]),at=(i,e)=>{let t=e&31;return t===0?i>>>0:(i<<t|i>>>32-t)>>>0},kn=(i,e)=>{let t=e&31;return t===0?i>>>0:(i>>>t|i<<32-t)>>>0},nt=(i,e)=>(i[e]|i[e+1]<<8|i[e+2]<<16|i[e+3]<<24)>>>0,Nt=(i,e,t)=>{i[e]=t&255,i[e+1]=t>>>8&255,i[e+2]=t>>>16&255,i[e+3]=t>>>24&255},Ft=(i,e)=>(i[e]<<24|i[e+1]<<16|i[e+2]<<8|i[e+3])>>>0,Lr=(i,e,t)=>{i[e]=t>>>24&255,i[e+1]=t>>>16&255,i[e+2]=t>>>8&255,i[e+3]=t&255};function I0(i){let e=Ft(i,0),t=Ft(i,4),n=Ft(i,8),s=Ft(i,12);return{blockSize:8,decryptBlock(r,a){let o=Ft(r,a),l=Ft(r,a+4),d=3337565984,c=2654435769;for(let h=0;h<32;h++)l=l-(((o<<4)+n^o+d^(o>>>5)+s)>>>0)>>>0,o=o-(((l<<4)+e^l+d^(l>>>5)+t)>>>0)>>>0,d=d-c>>>0;Lr(r,a,o),Lr(r,a+4,l)}}}function xo(i){return i=(i&2863311530)>>>1|(i&1431655765)<<1,i=(i&3435973836)>>>2|(i&858993459)<<2,((i&4042322160)>>>4|(i&252645135)<<4)>>>0}function go(i){return((i&255)<<24|(i&65280)<<8|i>>>8&65280|i>>>24)>>>0}function yo(i){i[1]=xo(i[1]);let e=xo(i[0]);i[0]=xo(i[2]),i[2]=e}function So(i){let e=i[0],t=i[1],n=i[2],s=(e^t^n)>>>0;s=(at(s,16)^at(s,8))>>>0;let r=(e<<24^n>>>8^t<<8^e>>>24)>>>0,a=(t<<24^e>>>8^n<<8^t>>>24)>>>0;e=(e^s^r)>>>0,t=(t^s^a)>>>0,n=(n^s^r>>>16^a<<16)>>>0,i[0]=e,i[1]=t,i[2]=n}function P0(i){let e=at(i[2],1),t=at(i[0],22);i[0]=at(t^(i[1]|~e),1),i[2]=at(e^(t|~i[1]),22),i[1]=(i[1]^(e|~t))>>>0}function F0(i){let e=new Uint32Array([Ft(i,0),Ft(i,4),Ft(i,8)]);So(e),yo(e),e[0]=go(e[0]),e[1]=go(e[1]),e[2]=go(e[2]);let t=new Uint32Array(3);return{blockSize:12,decryptBlock(n,s){t[0]=nt(n,s),t[1]=nt(n,s+4),t[2]=nt(n,s+8),yo(t);let r=45489;for(let a=0;a<11;a++)t[0]=(t[0]^e[0]^r<<16)>>>0,t[1]=(t[1]^e[1])>>>0,t[2]=(t[2]^e[2]^r)>>>0,So(t),P0(t),r<<=1,r&65536&&(r^=69649);t[0]=(t[0]^e[0]^r<<16)>>>0,t[1]=(t[1]^e[1])>>>0,t[2]=(t[2]^e[2]^r)>>>0,So(t),yo(t),Nt(n,s,t[0]),Nt(n,s+4,t[1]),Nt(n,s+8,t[2])}}}var N0=new Uint32Array([821772500,2678128395,1810681135,1059425402,505495343,2617265619,1610868032,3483355465,3218386727,2294005173,3791863952,2563806837,1852023008,365126098,3269944861,584384398,677919599,3229601881,4280515016,2002735330,1136869587,3744433750,2289869850,2731719981,2714362070,879511577,1639411079,575934255,717107937,2857637483,576097850,2731753936,1725645e3,2810460463,5111599,767152862,2543075244,1251459544,1383482551,3052681127,3089939183,3612463449,1878520045,1510570527,2189125840,2431448366,582008916,3163445557,1265446783,1354458274,3529918736,3202711853,3073581712,3912963487,3029263377,1275016285,4249207360,2905708351,3304509486,1442611557,3585198765,2712415662,2731849581,3248163920,2283946226,208555832,2766454743,1331405426,1447828783,3315356441,3108627284,2957404670,2981538698,3339933917,1669711173,286233437,1465092821,1782121619,3862771680,710211251,980974943,1651941557,430374111,2051154026,704238805,4128970897,3144820574,2857402727,948965521,3333752299,2227686284,718756367,2269778983,2731643755,718440111,2857816721,3616097120,1113355533,2478022182,410092745,1811985197,1944238868,2696854588,1415722873,1682284203,1060277122,1998114690,1503841958,82706478,2315155686,1068173648,845149890,2167947013,1768146376,1993038550,3566826697,3390574031,940016341,3355073782,2328040721,904371731,1205506512,4094660742,2816623006,825647681,85914773,2857843460,1249926541,1417871568,3287612,3211054559,3126306446,1975924523,1353700161,2814456437,2438597621,1800716203,722146342,2873936343,1151126914,4160483941,2877670899,458611604,2866078500,3483680063,770352098,2652916994,3367839148,3940505011,3585973912,3809620402,718646636,2504206814,2914927912,3631288169,2857486607,2860018678,575749918,2857478043,718488780,2069512688,3548183469,453416197,1106044049,3032691430,52586708,3378514636,3459808877,3211506028,1785789304,218356169,3571399134,3759170522,1194783844,1523787992,3007827094,1975193539,2555452411,1341901877,3045838698,3776907964,3217423946,2802510864,2889438986,1057244207,1636348243,3761863214,1462225785,2632663439,481089165,718503062,24497053,3332243209,3344655856,3655024856,3960371065,1195698900,2971415156,3710176158,2115785917,4027663609,3525578417,2524296189,2745972565,3564906415,1372086093,1452307862,2780501478,1476592880,3389271281,18495466,2378148571,901398090,891748256,3279637769,3157290713,2560960102,1447622437,4284372637,216884176,2086908623,1879786977,3588903153,2242455666,2938092967,3559082096,2810645491,758861177,1121993112,215018983,642190776,4169236812,1196255959,2081185372,3508738393,941322904,4124243163,2877523539,1848581667,2205260958,3180453958,2589345134,3694731276,550028657,2519456284,3789985535,2973870856,2093648313,443148163,46942275,2734146937,1117713533,1115362972,1523183689,3717140224,1551984063,522195092,4010518363,1776537470,960447360,4267822970,4005896314,1435016340,1929119313,2913464185,1310552629,3579470798,3724818106,2579771631,1594623892,417127293,2715217907,2696228731,1508390405,3994398868,3925858569,3695444102,4019471449,3129199795,3770928635,3520741761,990456497,4187484609,2783367035,21106139,3840405339,631373633,3783325702,532942976,396095098,3548038825,4267192484,2564721535,2011709262,2039648873,620404603,3776170075,2898526339,3612357925,4159332703,1645490516,223693667,1567101217,3362177881,1029951347,3470931136,3570957959,1550265121,119497089,972513919,907948164,3840628539,1613718692,3594177948,465323573,2659255085,654439692,2575596212,2699288441,3127702412,277098644,624404830,4100943870,2717858591,546110314,2403699828,3655377447,1321679412,4236791657,1045293279,4010672264,895050893,2319792268,494945126,1914543101,2777056443,3894764339,2219737618,311263384,4275257268,3458730721,669096869,3584475730,3835122877,3319158237,3949359204,2005142349,2713102337,2228954793,3769984788,569394103,3855636576,1425027204,108000370,2736431443,3671869269,3043122623,1750473702,2211081108,762237499,3972989403,2798899386,3061857628,2943854345,867476300,964413654,1591880597,1594774276,2179821409,552026980,3026064248,3726140315,2283577634,3110545105,2152310760,582474363,1582640421,1383256631,2043843868,3322775884,1217180674,463797851,2763038571,480777679,2718707717,2289164131,3118346187,214354409,200212307,3810608407,3025414197,2674075964,3997296425,1847405948,1342460550,510035443,4080271814,815934613,833030224,1620250387,1945732119,2703661145,3966000196,1388869545,3456054182,2687178561,2092620194,562037615,1356438536,3409922145,3261847397,1688467115,2150901366,631725691,3840332284,549916902,3455104640,394546491,837744717,2114462948,751520235,2221554606,2415360136,3999097078,2063029875,803036379,2702586305,821456707,3019566164,360699898,4018502092,3511869016,3677355358,2402471449,812317050,49299192,2570164949,3259169295,2816732080,3331213574,3101303564,2156015656,3705598920,3546263921,143268808,3200304480,1638124008,3165189453,3341807610,578956953,2193977524,3638120073,2333881532,807278310,658237817,2969561766,1641658566,11683945,3086995007,148645947,1138423386,4158756760,1981396783,2401016740,3699783584,380097457,2680394679,2803068651,3334260286,441530178,4016580796,1375954390,761952171,891809099,2183123478,157052462,3683840763,1592404427,341349109,2438483839,1417898363,644327628,2233032776,2353769706,2201510100,220455161,1815641738,182899273,2995019788,3627381533,3702638151,2890684138,1052606899,588164016,1681439879,4038439418,2405343923,4229449282,167996282,1336969661,1688053129,2739224926,1543734051,1046297529,1138201970,2121126012,115334942,1819067631,1902159161,1941945968,2206692869,1159982321,2381300288,637164959,3952098751,3893414151,1197506559,916448331,2350892612,2932787856,3199334847,4009478890,3905886544,1373570990,2450425862,4037870920,3778841987,2456817877,286293407,124026297,3001279700,1028597854,3115296800,4208886496,2691114635,2188540206,1430237888,1218109995,3572471700,308166588,570424558,2187009021,2455094765,307733056,1310360322,3135275007,1384269543,2388071438,863238079,2359263624,2801553128,3380786597,2831162807,1470087780,1728663345,4072488799,1090516929,532123132,2389430977,1132193179,2578464191,3051079243,1670234342,1434557849,2711078940,1241591150,3314043432,3435360113,3091448339,1812415473,2198440252,267246943,796911696,3619716990,38830015,1526438404,2806502096,374413614,2943401790,1489179520,1603809326,1920779204,168801282,260042626,2358705581,1563175598,2397674057,1356499128,2217211040,514611088,2037363785,2186468373,4022173083,2792511869,2913485016,1173701892,4200428547,3896427269,1334932762,2455136706,602925377,2835607854,1613172210,41346230,2499634548,2457437618,2188827595,41386358,4172255629,1313404830,2405527007,3801973774,2217704835,873260488,2528884354,2478092616,4012915883,2555359016,2006953883,2463913485,575479328,2218240648,2099895446,660001756,2341502190,3038761536,3888151779,3848713377,3286851934,1022894237,1620365795,3449594689,1551255054,15374395,3570825345,4249311020,4151111129,3181912732,310226346,1133119310,530038928,136043402,2476768958,3107506709,2544909567,1036173560,2367337196,1681395281,1758231547,3641649032,306774401,1575354324,3716085866,1990386196,3114533736,2455606671,1262092282,3124342505,2768229131,4210529083,1833535011,423410938,660763973,2187129978,1639812e3,3508421329,3467445492,310289298,272797111,2188552562,2456863912,310240523,677093832,1013118031,901835429,3892695601,1116285435,3036471170,1337354835,243122523,520626091,277223598,4244441197,4194248841,1766575121,594173102,316590669,742362309,3536858622,4176435350,3838792410,2501204839,1229605004,3115755532,1552908988,2312334149,979407927,3959474601,1148277331,176638793,3614686272,2083809052,40992502,1340822838,2731552767,3535757508,3560899520,1354035053,122129617,7215240,2732932949,3118912700,2718203926,2539075635,3609230695,3725561661,1928887091,2882293555,1988674909,2063640240,2491088897,1459647954,4189817080,2302804382,1113892351,2237858528,1927010603,4002880361,1856122846,1594404395,2944033133,3855189863,3474975698,1643104450,4054590833,3431086530,1730235576,2984608721,3084664418,2131803598,4178205752,267404349,1617849798,1616132681,1462223176,736725533,2327058232,551665188,2945899023,1749386277,2575514597,1611482493,674206544,2201269090,3642560800,728599968,1680547377,2620414464,1388111496,453204106,4156223445,1094905244,2754698257,2201108165,3757000246,2704524545,3922940700,3996465027,2645754912,532081118,2814278639,3530793624,1246723035,1689095255,2236679235,4194438865,2116582143,3859789411,157234593,2045505824,4245003587,1687664561,4083425123,605965023,672431967,1336064205,3376611392,214114848,4258466608,3232053071,489488601,605322005,3998028058,264917351,1912574028,756637694,436560991,202637054,135989450,85393697,2152923392,3896401662,2895836408,2145855233,3535335007,115294817,3147733898,1922296357,3464822751,4117858305,1037454084,2725193275,2127856640,1417604070,1148013728,1827919605,642362335,2929772533,909348033,1346338451,3547799649,297154785,1917849091,4161712827,2883604526,3968694238,1469521537,3780077382,3375584256,1763717519,136166297,4290970789,1295325189,2134727907,2798151366,1566297257,3672928234,2677174161,2672173615,965822077,2780786062,289653839,1133871874,3491843819,35685304,1068898316,418943774,672553190,642281022,2346158704,1954014401,3037126780,4079815205,2030668546,3840588673,672283427,1776201016,359975446,3750173538,555499703,2769985273,1324923,69110472,152125443,3176785106,3822147285,1340634837,798073664,1434183902,15393959,216384236,1303690150,3881221631,3711134124,3960975413,106373927,2578434224,1455997841,1801814300,1578393881,1854262133,3188178946,3258078583,2302670060,1539295533,3505142565,3078625975,2372746020,549938159,3278284284,2620926080,181285381,2865321098,3970029511,68876850,488006234,1728155692,2608167508,836007927,2435231793,919367643,3339422534,3655756360,1457871481,40520939,1380155135,797931188,234455205,2255801827,3990488299,397000196,739833055,3077865373,2871719860,4022553888,772369276,390177364,3853951029,557662966,740064294,1640166671,1699928825,3535942136,622006121,3625353122,68743880,1742502,219489963,1664179233,1577743084,1236991741,410585305,2366487942,823226535,1050371084,3426619607,3586839478,212779912,4147118561,1819446015,1911218849,530248558,3486241071,3252585495,2886188651,3410272728,2342195030,20547779,2982490058,3032363469,3631753222,312714466,1870521650,1493008054,3491686656,615382978,4103671749,2534517445,1932181,2196105170,278426614,6369430,3274544417,2913018367,697336853,2143000447,2946413531,701099306,1558357093,2805003052,3500818408,2321334417,3567135975,216290473,3591032198,23009561,1996984579,3735042806,2024298078,3739440863,569400510,2339758983,3016033873,3097871343,3639523026,3844324983,3256173865,795471839,2951117563,4101031090,4091603803,3603732598,971261452,534414648,428311343,3389027175,2844869880,694888862,1227866773,2456207019,3043454569,2614353370,3749578031,3676663836,459166190,4132644070,1794958188,51825668,2252611902,3084671440,2036672799,3436641603,1099053433,2469121526,3059204941,1323291266,2061838604,1018778475,2233344254,2553501054,334295216,3556750194,1065731521,183467730,2127105028,745436345,2601412319,2788391185,3093987327,500390133,1155374404,389092991,150729210,3891597772,3523549952,1935325696,716645080,946045387,2901812282,1774124410,3869435775,4039581901,3293136918,3438657920,948246080,363898952,3867875531,1286266623,1598556673,68334250,630723836,1104211938,1312863373,613332731,2377784574,1101634306,441780740,3129959883,1917973735,2510624549,3238456535,2544211978,3308894634,1299840618,4076074851,1756332096,3977027158,297047435,3790297736,2265573040,3621810518,1311375015,1667687725,47300608,3299642885,2474112369,201668394,1468347890,576830978,3594690761,3742605952,1958042578,1747032512,3558991340,1408974056,3366841779,682131401,1033214337,1545599232,4265137049,206503691,103024618,2855227313,1337551222,2428998917,2963842932,4015366655,3852247746,2796956967,3865723491,3747938335,247794022,3755824572,702416469,2434691994,397379957,851939612,2314769512,218229120,1380406772,62274761,214451378,3170103466,2276210409,3845813286,28563499,446592073,1693330814,3453727194,29968656,3093872512,220656637,2470637031,77972100,1667708854,1358280214,4064765667,2395616961,325977563,4277240721,4220025399,3605526484,3355147721,811859167,3069544926,3962126810,652502677,3075892249,4132761541,3498924215,1217549313,3250244479,3858715919,3053989961,1538642152,2279026266,2875879137,574252750,3324769229,2651358713,1758150215,141295887,2719868960,3515574750,4093007735,4194485238,1082055363,3417560400,395511885,2966884026,179534037,3646028556,3738688086,1092926436,2496269142,257381841,3772900718,1636087230,1477059743,2499234752,3811018894,2675660129,3285975680,90732309,1684827095,1150307763,1723134115,3237045386,1769919919,1240018934,815675215,750138730,2239792499,1234303040,1995484674,138143821,675421338,1145607174,1936608440,3238603024,2345230278,2105974004,323969391,779555213,3004902369,2861610098,1017501463,2098600890,2628620304,2940611490,2682542546,1171473753,3656571411,3687208071,4091869518,393037935,159126506,1662887367,1147106178,391545844,3452332695,1891500680,3016609650,1851642611,546529401,1167818917,3194020571,2848076033,3953471836,575554290,475796850,4134673196,450035699,2351251534,844027695,1080539133,86184846,1554234488,3692025454,1972511363,2018339607,1491841390,1141460869,1061690759,4244549243,2008416118,2351104703,2868147542,1598468138,722020353,1027143159,212344630,1387219594,1725294528,3745187956,2500153616,458938280,4129215917,1828119673,544571780,3503225445,2297937496,1241802790,267843827,2694610800,1397140384,1558801448,3782667683,1806446719,929573330,2234912681,400817706,616011623,4121520928,3603768725,1761550015,1968522284,4053731006,4192232858,4005120285,872482584,3140537016,3894607381,2287405443,1963876937,3663887957,1584857e3,2975024454,1833426440,4025083860,4143615901,749497569,1285769319,3795025788,2514159847,23610292,3974978748,844452780,3214870880,3751928557,2213566365,1676510905,448177848,3730751033,4086298418,2307502392,871450977,3222878141,4110862042,3831651966,2735270553,1310974780,2043402188,1218528103,2736035353,4274605013,2702448458,3936360550,2693061421,162023535,2827510090,687910808,23484817,3784910947,3371371616,779677500,3503626546,3473927188,4157212626,3500679282,4248902014,2466621104,3899384794,1958663117,925738300,1283408968,3669349440,1840910019,137959847,2679828185,1239142320,1315376211,1547541505,1690155329,739140458,3128809933,3933172616,3876308834,905091803,1548541325,4040461708,3095483362,144808038,451078856,676114313,2861728291,2469707347,993665471,373509091,2599041286,4025009006,4170239449,2149739950,3275793571,3749616649,2794760199,1534877388,572371878,2590613551,1753320020,3467782511,1405125690,4270405205,633333386,3026356924,3475123903,632057672,2846462855,1404951397,3882875879,3915906424,195638627,2385783745,3902872553,1233155085,3355999740,2380578713,2702246304,2144565621,3663341248,3894384975,2502479241,4248018925,3094885567,1594115437,572884632,3385116731,767645374,1331858858,1475698373,3793881790,3532746431,1321687957,619889600,1121017241,3440213920,2070816767,2833025776,1933951238,4095615791,890643334,3874130214,859025556,360630002,925594799,1764062180,3920222280,4078305929,979562269,2810700344,4087740022,1949714515,546639971,1165388173,3069891591,1495988560,922170659,1291546247,2107952832,1813327274,3406010024,3306028637,4241950635,153207855,2313154747,1608695416,1150242611,1967526857,721801357,1220138373,3691287617,3356069787,2112743302,3281662835,1111556101,1778980689,250857638,2298507990,673216130,2846488510,3207751581,3562756981,3008625920,3417367384,2198807050,529510932,3547516680,3426503187,2364944742,102533054,2294910856,1617093527,1204784762,3066581635,1019391227,1069574518,1317995090,1691889997,3661132003,510022745,3238594800,1362108837,1817929911,2184153760,805817662,1953603311,3699844737,120799444,2118332377,207536705,2282301548,4120041617,145305846,2508124933,3086745533,3261524335,1877257368,2977164480,3160454186,2503252186,4221677074,759945014,254147243,2767453419,3801518371,629083197,2471014217,907280572,3900796746,940896768,2751021123,2625262786,3161476951,3661752313,3260732218,1425318020,2977912069,1496677566,3988592072,2140652971,3126511541,3069632175,977771578,1392695845,1698528874,1411812681,1369733098,1343739227,3620887944,1142123638,67414216,3102056737,3088749194,1626167401,2546293654,3941374235,697522451,33404913,143560186,2595682037,994885535,1247667115,3859094837,2699155541,3547024625,4114935275,2968073508,3199963069,2732024527,1237921620,951448369,1898488916,1211705605,2790989240,2233243581,3598044975,2246066201,858518887,1714274303,3485882003,713916271,2879113490,3730835617,539548191,36158695,1298409750,419087104,1358007170,749914897,2989680476,1261868530,2995193822,2690628854,3443622377,3780124940,3796824509,2976433025,4259637129,1551479e3,512490819,1296650241,951993153,2436689437,2460458047,144139966,3136204276,310820559,3068840729,643875328,1969602020,1680088954,2185813161,3283332454,672358534,198762408,896343282,276269502,3014846926,84060815,197145886,376173866,3943890818,3813173521,3545068822,1316698879,1598252827,2633424951,1233235075,859989710,2358460855,3503838400,3409603720,1203513385,1193654839,2792018475,2060853022,207403770,1144516871,3068631394,1121114134,177607304,3785736302,326409831,1929119770,2983279095,4183308101,3474579288,3200513878,3228482096,119610148,1170376745,3378393471,3163473169,951863017,3337026068,3135789130,2907618374,1183797387,2015970143,4045674555,2182986399,2952138740,3928772205,384012900,2454997643,10178499,2879818989,2596892536,111523738,2995089006,451689641,3196290696,235406569,1441906262,3890558523,3013735005,4158569349,1644036924,376726067,1006849064,3664579700,2041234796,1021632941,1374734338,2566452058,371631263,4007144233,490221539,206551450,3140638584,1053219195,1853335209,3412429660,3562156231,735133835,1623211703,3104214392,2738312436,4096837757,3366392578,3110964274,3956598718,3196820781,2038037254,3877786376,2339753847,300912036,3766732888,2372630639,1516443558,4200396704,1574567987,4069441456,4122592016,2699739776,146372218,2748961456,2043888151,35287437,2596680554,655490400,1132482787,110692520,1031794116,2188192751,1324057718,1217253157,919197030,686247489,3261139658,1028237775,3135486431,3059715558,2460921700,986174950,2661811465,4062904701,2752986992,3709736643,367056889,1353824391,731860949,1650113154,1778481506,784341916,357075625,3608602432,1074092588,2480052770,3811426202,92751289,877911070,3600361838,1231880047,480201094,3756190983,3094495953,434011822,87971354,363687820,1717726236,1901380172,3926403882,2481662265,400339184,1490350766,2661455099,1389319756,2558787174,784598401,1983468483,30828846,3550527752,2716276238,3841122214,1765724805,1955612312,1277890269,1333098070,1564029816,2704417615,1026694237,3287671188,1260819201,3349086767,1016692350,1582273796,1073413053,1995943182,694588404,1025494639,3323872702,3551898420,4146854327,453260480,1316140391,1435673405,3038941953,3486689407,1622062951,403978347,817677117,950059133,4246079218,3278066075,1486738320,1417279718,481875527,2549965225,3933690356,760697757,1452955855,3897451437,1177426808,1702951038,4085348628,2447005172,1084371187,3516436277,3068336338,1073369276,1027665953,3284188590,1230553676,1368340146,2226246512,267243139,2274220762,4070734279,2497715176,2423353163,2504755875,3793104909,3151888380,2817252029,895778965,2005530807,3871412763,237245952,86829237,296341424,3851759377,3974600970,2475086196,709006108,1994621201,2972577594,937287164,3734691505,168608556,3189338153,2225080640,3139713551,3033610191,3025041904,77524477,185966941,1208824168,2344345178,1721625922,3354191921,1066374631,1927223579,1971335949,2483503697,1551748602,2881383779,2856329572,3003241482,48746954,1398218158,2050065058,313056748,4255789917,393167848,1912293076,940740642,3465845460,3091687853,2522601570,2197016661,1727764327,364383054,492521376,1291706479,3264136376,1474851438,1685747964,2575719748,1619776915,1814040067,970743798,1561002147,2925768690,2123093554,1880132620,3151188041,697884420,2550985770,2607674513,2659114323,110200136,1489731079,997519150,1378877361,3527870668,478029773,2766872923,1022481122,431258168,1112503832,897933369,2635587303,669726182,3383752315,918222264,163866573,3246985393,3776823163,114105080,1903216136,761148244,3571337562,1690750982,3166750252,1037045171,1888456500,2010454850,642736655,616092351,365016990,1185228132,4174898510,1043824992,2023083429,2241598885,3863320456,3279669087,3674716684,108438443,2132974366,830746235,606445527,4173263986,2204105912,1844756978,2532684181,4245352700,2969441100,3796921661,1335562986,4061524517,2720232303,2679424040,634407289,885462008,3294724487,3933892248,2094100220,339117932,4048830727,3202280980,1458155303,2689246273,1022871705,2464987878,3714515309,353796843,2822958815,4256850100,4052777845,551748367,618185374,3778635579,4020649912,1904685140,3069366075,2670879810,3407193292,2954511620,4058283405,2219449317,3135758300,1120655984,3447565834,1474845562,3577699062,550456716,3466908712,2043752612,881257467,869518812,2005220179,938474677,3305539448,3850417126,1315485940,3318264702,226533026,965733244,321539988,1136104718,804158748,573969341,3708209826,937399083,3290727049,2901666755,1461057207,4013193437,4066861423,3242773476,2421326174,1581322155,3028952165,786071460,3900391652,3918438532,1485433313,4023619836,3708277595,3678951060,953673138,1467089153,1930354364,1533292819,2492563023,1346121658,1685000834,1965281866,3765933717,4190206607,2052792609,3515332758,690371149,3125873887,2180283551,2903598061,3933952357,436236910,289419410,14314871,1242357089,2904507907,1616633776,2666382180,585885352,3471299210,2699507360,1432659641,277164553,3354103607,770115018,2303809295,3741942315,3177781868,2853364978,2269453327,3774259834,987383833,1290892879,225909803,1741533526,890078084,1496906255,1111072499,916028167,243534141,1252605537,2204162171,531204876,290011180,3916834213,102027703,237315147,209093447,1486785922,220223953,2758195998,4175039106,82940208,3127791296,2569425252,518464269,1353887104,3941492737,2377294467,3935040926]);function U0(i){let e=new Uint32Array(32),t=new Uint32Array([Ft(i,0),Ft(i,4),Ft(i,8),Ft(i,12)]),n=new Uint32Array(4),s=c=>t[c>>2]>>>(3-(c&3))*8&255,r=c=>n[c>>2]>>>(3-(c&3))*8&255,a=(c,h)=>N0[c*256+h];for(let c=0;c<=16;c+=16)n[0]=t[0]^a(4,s(13))^a(5,s(15))^a(6,s(12))^a(7,s(14))^a(6,s(8)),n[1]=t[2]^a(4,r(0))^a(5,r(2))^a(6,r(1))^a(7,r(3))^a(7,s(10)),n[2]=t[3]^a(4,r(7))^a(5,r(6))^a(6,r(5))^a(7,r(4))^a(4,s(9)),n[3]=t[1]^a(4,r(10))^a(5,r(9))^a(6,r(11))^a(7,r(8))^a(5,s(11)),e[c+0]=a(4,r(8))^a(5,r(9))^a(6,r(7))^a(7,r(6))^a(4,r(2)),e[c+1]=a(4,r(10))^a(5,r(11))^a(6,r(5))^a(7,r(4))^a(5,r(6)),e[c+2]=a(4,r(12))^a(5,r(13))^a(6,r(3))^a(7,r(2))^a(6,r(9)),e[c+3]=a(4,r(14))^a(5,r(15))^a(6,r(1))^a(7,r(0))^a(7,r(12)),t[0]=n[2]^a(4,r(5))^a(5,r(7))^a(6,r(4))^a(7,r(6))^a(6,r(0)),t[1]=n[0]^a(4,s(0))^a(5,s(2))^a(6,s(1))^a(7,s(3))^a(7,r(2)),t[2]=n[1]^a(4,s(7))^a(5,s(6))^a(6,s(5))^a(7,s(4))^a(4,r(1)),t[3]=n[3]^a(4,s(10))^a(5,s(9))^a(6,s(11))^a(7,s(8))^a(5,r(3)),e[c+4]=a(4,s(3))^a(5,s(2))^a(6,s(12))^a(7,s(13))^a(4,s(8)),e[c+5]=a(4,s(1))^a(5,s(0))^a(6,s(14))^a(7,s(15))^a(5,s(13)),e[c+6]=a(4,s(7))^a(5,s(6))^a(6,s(8))^a(7,s(9))^a(6,s(3)),e[c+7]=a(4,s(5))^a(5,s(4))^a(6,s(10))^a(7,s(11))^a(7,s(7)),n[0]=t[0]^a(4,s(13))^a(5,s(15))^a(6,s(12))^a(7,s(14))^a(6,s(8)),n[1]=t[2]^a(4,r(0))^a(5,r(2))^a(6,r(1))^a(7,r(3))^a(7,s(10)),n[2]=t[3]^a(4,r(7))^a(5,r(6))^a(6,r(5))^a(7,r(4))^a(4,s(9)),n[3]=t[1]^a(4,r(10))^a(5,r(9))^a(6,r(11))^a(7,r(8))^a(5,s(11)),e[c+8]=a(4,r(3))^a(5,r(2))^a(6,r(12))^a(7,r(13))^a(4,r(9)),e[c+9]=a(4,r(1))^a(5,r(0))^a(6,r(14))^a(7,r(15))^a(5,r(12)),e[c+10]=a(4,r(7))^a(5,r(6))^a(6,r(8))^a(7,r(9))^a(6,r(2)),e[c+11]=a(4,r(5))^a(5,r(4))^a(6,r(10))^a(7,r(11))^a(7,r(6)),t[0]=n[2]^a(4,r(5))^a(5,r(7))^a(6,r(4))^a(7,r(6))^a(6,r(0)),t[1]=n[0]^a(4,s(0))^a(5,s(2))^a(6,s(1))^a(7,s(3))^a(7,r(2)),t[2]=n[1]^a(4,s(7))^a(5,s(6))^a(6,s(5))^a(7,s(4))^a(4,r(1)),t[3]=n[3]^a(4,s(10))^a(5,s(9))^a(6,s(11))^a(7,s(8))^a(5,r(3)),e[c+12]=a(4,s(8))^a(5,s(9))^a(6,s(7))^a(7,s(6))^a(4,s(3)),e[c+13]=a(4,s(10))^a(5,s(11))^a(6,s(5))^a(7,s(4))^a(5,s(7)),e[c+14]=a(4,s(12))^a(5,s(13))^a(6,s(3))^a(7,s(2))^a(6,s(8)),e[c+15]=a(4,s(14))^a(5,s(15))^a(6,s(1))^a(7,s(0))^a(7,s(13));for(let c=16;c<32;c++)e[c]&=31;let o=(c,h,u)=>{let p=at(h+c>>>0,u);return((a(0,p>>>24)^a(1,p>>>16&255))-a(2,p>>>8&255)>>>0)+a(3,p&255)>>>0},l=(c,h,u)=>{let p=at((h^c)>>>0,u);return(a(0,p>>>24)-a(1,p>>>16&255)+a(2,p>>>8&255)>>>0^a(3,p&255))>>>0},d=(c,h,u)=>{let p=at(h-c>>>0,u);return((a(0,p>>>24)+a(1,p>>>16&255)^a(2,p>>>8&255))>>>0)-a(3,p&255)>>>0};return{blockSize:8,decryptBlock(c,h){let u=Ft(c,h),p=Ft(c,h+4);u=(u^o(p,e[15],e[31]))>>>0,p=(p^d(u,e[14],e[30]))>>>0,u=(u^l(p,e[13],e[29]))>>>0,p=(p^o(u,e[12],e[28]))>>>0,u=(u^d(p,e[11],e[27]))>>>0,p=(p^l(u,e[10],e[26]))>>>0,u=(u^o(p,e[9],e[25]))>>>0,p=(p^d(u,e[8],e[24]))>>>0,u=(u^l(p,e[7],e[23]))>>>0,p=(p^o(u,e[6],e[22]))>>>0,u=(u^d(p,e[5],e[21]))>>>0,p=(p^l(u,e[4],e[20]))>>>0,u=(u^o(p,e[3],e[19]))>>>0,p=(p^d(u,e[2],e[18]))>>>0,u=(u^l(p,e[1],e[17]))>>>0,p=(p^o(u,e[0],e[16]))>>>0,Lr(c,h,p),Lr(c,h+4,u)}}}function O0(i){let n=new Uint32Array(34),s=new Uint32Array([nt(i,0),nt(i,4),nt(i,8),nt(i,12)]);n[0]=3084996963;for(let d=1;d<34;d++)n[d]=n[d-1]+2654435769>>>0;let r=0,a=0,o=0,l=0;for(let d=0;d<3*34;d++)r=n[o]=at(n[o]+r+a>>>0,3),a=s[l]=at(s[l]+r+a>>>0,r+a),o=(o+1)%34,l=l+1&3;return{blockSize:8,decryptBlock(d,c){let h=nt(d,c),u=nt(d,c+4);for(let p=16;p>=1;p--)u=(kn(u-n[2*p+1]>>>0,h)^h)>>>0,h=(kn(h-n[2*p]>>>0,u)^u)>>>0;Nt(d,c,h-n[0]>>>0),Nt(d,c+4,u-n[1]>>>0)}}}function k0(i){let n=new Uint32Array(44),s=new Uint32Array([nt(i,0),nt(i,4),nt(i,8),nt(i,12)]);n[0]=3084996963;for(let d=1;d<44;d++)n[d]=n[d-1]+2654435769>>>0;let r=0,a=0,o=0,l=0;for(let d=0;d<3*44;d++)r=n[o]=at(n[o]+r+a>>>0,3),a=s[l]=at(s[l]+r+a>>>0,r+a),o=(o+1)%44,l=l+1&3;return{blockSize:16,decryptBlock(d,c){let h=nt(d,c),u=nt(d,c+4),p=nt(d,c+8),x=nt(d,c+12);p=p-n[2*20+3]>>>0,h=h-n[2*20+2]>>>0;for(let g=20;g>=1;g--){let m=x;x=p,p=u,u=h,h=m;let f=at(Math.imul(x,2*x+1>>>0)>>>0,5),_=at(Math.imul(u,2*u+1>>>0)>>>0,5);p=(kn(p-n[2*g+1]>>>0,_)^f)>>>0,h=(kn(h-n[2*g]>>>0,f)^_)>>>0}Nt(d,c,h),Nt(d,c+4,u-n[0]>>>0),Nt(d,c+8,p),Nt(d,c+12,x-n[1]>>>0)}}}var hs=new Uint32Array([164676729,684261344,2225761337,2645389959,2113903587,3559293793,3379405268,2037697683,2245023790,709580549,480340578,3283953565,253699557,1365260079,3331703291,1300230628,2925489140,225635910,4280540810,2983169667,4048093922,1050156610,2348105398,2135685292,2204311427,630653445,1991239556,981021140,1334076496,1550107638,554327832,3331877414,687138854,979413020,3544229476,2124947652,1382451141,2128466219,849419549,2627661958,2163664945,2876179629,1459329875,2335050076,3062191790,3525643021,692746017,3793728083,2920507209,3895111302,2469810436,2571127398,2024244444,3063654475,67397523,601578526,1187701206,803373364,1512192322,409193819,3247490787,132102214,1857587222,755878986,2764877401,932734733,3422196883,1330126149,3942419624,3675335126,2957286944,257165307,1634195880,3522451299,1303025347,1005345112,2880151572,3066876417,953558943,40378901,2402774229,153887614,3217384851,847813932,2236300949,96181059,2110610893,2687406700,4209321957,916570928,873652654,4065850466,1011817841,815982601,1759901009,2623650372,1575815864,1976437192,2522151230,1770785994,607957988,721824663,255561118,14700767,4233978214,3814691464,3229177101,93433576,2387811956,1979594104,795706010,4127924654,2515069837,1721321579,2417851803,4251807281,277916911,3764850136,3669157522,3446489957,3845731604,989021680,1648491597,1175298979,2077177641,2347880928,346734704,361229653,989691198,3539115521,698995190,4021357651,3476784911,3021247324,1715758573,38456007,1504134337,489240231,3696757414,3478604968,67795472,1826101255,2325265996,2899222627,3275657909,3521175613,3005370750,546487571,946547786,1390992728,1483042299,1350697841,1098979478,3812093822,3550458137,3380547062,1761517595,2706417381,1428523362,3949982747,3620326778,2786708894,3169883510,645054579,4026792764,1253549323,344199786,1216063921,2790246854,4136992073,951085685,3716177869,1674613967,4112292254,447009603,3091813012,3466563225,3221018480,3351410124,931419047,2065808947,964641213,1318375729,2462850968,1494608465,2583191991,3382184584,494206303,2963576312,1632497360,3044511466,1497463085,4203790840,871900340,3298186098,1073141072,1285947072,2251352420,1530903510,2107796040,2986550042,69825812,761500422,783364425,379867762,1394891168,2388609138,4184262617,118656448,222616418,2949174573,103899441,3627608014,465837312,976129039,3934487422,3112465277,330975377,3304634697,2799086771,2719337934,2203681675,1808902705,4118404434,565788563,4111951745,410910174,3914001270,725155156,1126031834,2872657957,2597520527,3756667562,1704227811,1648326755,4080299097,2872751749,860268811,1800815678,3336438264,2369920960,2601439500,2297537001,1421996073,2112542075,2373690406,1291130762,1427799242,446324488,4241904057,627069314,3776956099,3070072438,863711271,3083397908,2657079344,1800921940,2911976695,2115397773,1485253225,741328863,3817458886,812879345,136619828,3782834827,2762528123,1532827963,3366465691,1945741688,1933151538,257513278,3923716867,3903174344,2223834884,2564789186,1913265603,1750017434,2486937672,2788622674,2252037795,3514537867,1838897391,175115732,2805806783,2389313577,2257959956,3814405191,2470102376,2291445794,793844775,3724266556,6709942,293372926,1309848596,3267143526,976219152,4099286048,1434005034,1190516823,3470403022,3277856059,1811983174,4021066792,3015921735,1629355747,628896263,4258628738,991221839,599706468,2692084643,143625901,128840024,2006357052,4207591229,3231133901,4150761833,3661949421,746933266,898850723,788888991,1762010360,481344253,2064498118,2165253051,4203911706,1838586391,1732417435,1957461253,17720772,2258884963,4178032032,3489934291,361594115,679117397,3148363375,158260275,563178107,2008378246,2501255929,2797987408,2364151761,3448529596,2748724275,898263293,261856572,3601475931,4264769610,3221255054,3446139695,3807079874,2536737538,113898054,1100804525,730054725,925102474,3411751049,369879767,1565083222,905488203,508456094,235965,1732667520,3021424689,2901681074,3397474995,1516475879,808085445,2346402923,277843876,270679770,2461578379,2134429934,2871460308,40031253,2938260016,3017312954,4172465071,3673681776,3432502199,3915467628,732872692,1895204815,946639190,3456708325,32013734,1827217002,3145452676,3348245536,2637918717,101597638,3612938005,1308867399,406591886,1676587584,769389722,1834793556,2453098671,4192289334,2016941611,1500671090,2176214880,3140036289,1218498061,2797619565,2906869883,1905084778,2649773999,1152499174,88299228,3732729141,3575255947,1644727497,897778449,3379494050,1752139500,2390215528,1675744952,3356465016,2042925565,457992178,1919520125,1580633137,4158217774,2714978623,3705226046,2305758546,1271188090,2798762740,2779344332,200248134,2708077991,1960788151,1310754820,2591385095,59672520,539041348,2340082879,3326099253,407429997,2159915064,509774108,1681727751,3204765432,554249356,4131713929,125321294,2071506360,2730831187,1108703934,2720349742,2079585454,2163578105,2503054567,2011927277,3011602736,3666711350,3208934505,4067267715,4000296661,1899434549,3728891763,3034947395,2109615438,758624645,1239194211,2562956696,318884258,949689279,202922125,2753675706,2057537116,1910539608,1012726954,2099485860,43506141,3621529648,1261928491,1948822356,2934833991,1262467973,1764699912,323901326,920248511,2928369615,3988340431,723985550,386839023,2110095318,511053590,2970838529,2253265819,3622466329,985166269,3483686767,3810252674,230601833,2881052769,1399912541,4289756727,3660632315,3955849142,194556943,978128870,3746546283,362607146,3264796386,729345898,1638484672,2874544519,351183088,3742187876,430928110]);function H0(i){let e=new Uint32Array(40),t=new Uint32Array(15);for(let a=0;a<4;a++)t[a]=nt(i,a*4);t[4]=4;for(let a=0;a<4;a++){for(let o=0;o<15;o++)t[o]=(t[o]^at((t[(o+8)%15]^t[(o+13)%15])>>>0,3)^4*o+a)>>>0;for(let o=0;o<4;o++)for(let l=0;l<15;l++)t[l]=at(t[l]+hs[(t[(l+14)%15]>>>0)%512]>>>0,9);for(let o=0;o<10;o++)e[10*a+o]=t[4*o%15]}for(let a=5;a<37;a+=2){let o=(e[a]|3)>>>0,l=((~o^o<<1)&(~o^o>>>1)&2147483646)>>>0;l&=l>>>1,l&=l>>>2,l&=l>>>4,l|=l<<1,l|=l<<2,l|=l<<4,l&=2147483644,o=(o^at(hs[265+(e[a]&3)],e[a-1])&l)>>>0,e[a]=o}let n=a=>hs[a&511],s=a=>hs[a&255],r=a=>hs[(a&255)+256];return{blockSize:16,decryptBlock(a,o){let l=nt(a,o),d=nt(a,o+4),c=nt(a,o+8),h=nt(a,o+12);l=l+e[36]>>>0,d=d+e[37]>>>0,c=c+e[38]>>>0,h=h+e[39]>>>0;for(let u=0;u<8;u++){c=(c^s(h))+r(h>>>8)>>>0,d=d+s(h>>>16)>>>0,h=kn(h,24),l=(l^r(h))>>>0,u%4===0&&(h=h+l>>>0),u%4===1&&(h=h+c>>>0);let p=h;h=c,c=d,d=l,l=p}for(let u=0;u<16;u++){let p=kn(h,13),x=at(Math.imul(h,e[35-2*u])>>>0,10),g=p+e[34-2*u]>>>0,m=at((n(g)^kn(x,5)^x)>>>0,x);d=d-at(g,kn(x,5))>>>0,u<8?(c=c-m>>>0,l=(l^x)>>>0):(l=l-m>>>0,c=(c^x)>>>0),h=c,c=d,d=l,l=p}for(let u=0;u<8;u++){u%4===2&&(h=h-l>>>0),u%4===3&&(h=h-c>>>0),c=(c^r(h))>>>0,d=d-s(h>>>24)>>>0;let p=at(h,24);l=(l-r(h>>>16)>>>0^s(p))>>>0,h=c,c=d,d=l,l=p}l=l-e[0]>>>0,d=d-e[1]>>>0,c=c-e[2]>>>0,h=h-e[3]>>>0,Nt(a,o,l),Nt(a,o+4,d),Nt(a,o+8,c),Nt(a,o+12,h)}}}function On(i,e){let t=(i&65535)*(e&65535);if(t!==0){let n=t&65535,s=t>>>16;return n-s+(n<s?1:0)&65535}return 1-i-e&65535}function Rr(i){let e=i&65535;for(let t=0;t<15;t++)e=On(e,e),e=On(e,i);return e}function G0(i){let n=new Uint16Array(52);for(let r=0;r<8;r++)n[r]=i[2*r]<<8|i[2*r+1];for(let r=8;r<52;r++){let a=Math.floor(r/8)*8-8;n[r]=(n[a+(r+1)%8]<<9|n[a+(r+2)%8]>>>7)&65535}let s=new Uint16Array(52);for(let r=0;r<8;r++)s[r*6+0]=Rr(n[(8-r)*6+0]),s[r*6+1]=-n[(8-r)*6+1+(r>0?1:0)]&65535,s[r*6+2]=-n[(8-r)*6+2-(r>0?1:0)]&65535,s[r*6+3]=Rr(n[(8-r)*6+3]),s[r*6+4]=n[(7-r)*6+4],s[r*6+5]=n[(7-r)*6+5];return s[8*6+0]=Rr(n[0]),s[8*6+1]=-n[1]&65535,s[8*6+2]=-n[2]&65535,s[8*6+3]=Rr(n[3]),{blockSize:8,decryptBlock(r,a){let o=r[a]<<8|r[a+1],l=r[a+2]<<8|r[a+3],d=r[a+4]<<8|r[a+5],c=r[a+6]<<8|r[a+7];for(let h=0;h<8;h++){o=On(o,s[h*6+0]),l=l+s[h*6+1]&65535,d=d+s[h*6+2]&65535,c=On(c,s[h*6+3]);let u=o^d;u=On(u,s[h*6+4]);let p=u+(l^c)&65535;p=On(p,s[h*6+5]),u=u+p&65535,o^=p,c^=u,u^=l,l=d^p,d=u}o=On(o,s[8*6+0]),d=d+s[8*6+1]&65535,l=l+s[8*6+2]&65535,c=On(c,s[8*6+3]),r[a]=o>>>8,r[a+1]=o&255,r[a+2]=d>>>8,r[a+3]=d&255,r[a+4]=l>>>8,r[a+5]=l&255,r[a+6]=c>>>8,r[a+7]=c&255}}}var Yd=[[4,10,9,2,13,8,0,14,6,11,1,12,7,15,5,3],[14,11,4,12,6,13,15,10,2,3,8,1,0,7,5,9],[5,8,1,13,10,3,4,2,14,15,12,7,6,0,9,11],[7,13,10,1,0,8,9,15,14,4,6,12,11,2,5,3],[6,12,7,1,5,15,13,8,4,10,9,14,0,3,11,2],[4,11,10,0,7,2,1,13,3,6,8,5,9,12,15,14],[13,11,4,1,3,15,5,9,0,10,14,7,6,8,2,12],[1,15,13,0,5,7,10,4,9,2,3,14,6,11,8,12]],Br=(()=>{let i=[new Uint32Array(256),new Uint32Array(256),new Uint32Array(256),new Uint32Array(256)];for(let e=0;e<4;e++)for(let t=0;t<256;t++){let n=Yd[2*e][t&15]|Yd[2*e+1][t>>>4]<<4;i[e][t]=at(n,11+8*e)}return i})();function z0(i){let e=new Uint32Array(8);for(let n=0;n<8;n++)e[n]=nt(i,n*4);let t=n=>(Br[3][n>>>24]^Br[2][n>>>16&255]^Br[1][n>>>8&255]^Br[0][n&255])>>>0;return{blockSize:8,decryptBlock(n,s){let r=nt(n,s),a=nt(n,s+4);a^=t(r+e[0]>>>0),r^=t(a+e[1]>>>0),a^=t(r+e[2]>>>0),r^=t(a+e[3]>>>0),a^=t(r+e[4]>>>0),r^=t(a+e[5]>>>0),a^=t(r+e[6]>>>0),r^=t(a+e[7]>>>0);for(let o=0;o<3;o++)a^=t(r+e[7]>>>0),r^=t(a+e[6]>>>0),a^=t(r+e[5]>>>0),r^=t(a+e[4]>>>0),a^=t(r+e[3]>>>0),r^=t(a+e[2]>>>0),a^=t(r+e[1]>>>0),r^=t(a+e[0]>>>0);Nt(n,s,a>>>0),Nt(n,s+4,r>>>0)}}}function $d(i,e){switch(i&7){case 0:return I0(e);case 1:return F0(e);case 2:return U0(e);case 3:return O0(e);case 4:return k0(e);case 5:return H0(e);case 6:return G0(e);case 7:return z0(e);default:throw new Error(`Unsupported ModulusCipher algorithm: ${i&7}`)}}function Dr(i,e,t,n){let s=n-n%i.blockSize;for(let r=0;r<s;r+=i.blockSize)i.decryptBlock(e,t+r)}function bo(i){if(i.length<34)throw new Error(`ModulusCipher payload too short: ${i.length}`);let e=new Uint8Array(i),t=$d(e[1],L0),n=e.length-34,s=1024-1024%t.blockSize;n>4*s&&Dr(t,e,2+Math.floor(n/2),s),n>s&&(Dr(t,e,e.length-s,s),Dr(t,e,2,s));let r=$d(e[0],e.subarray(2,34));return Dr(r,e,34,n),e.subarray(34)}var le=256,Be=100,_o=255,V0=[209,115,82,246,210,154,203,39,62,175,89,49,55,179,231,162],W0=94,q0=61,X0=[252,207,171];function Mo(i){let e=new Uint8Array(i.length),t=W0;for(let n=0;n<i.length;n++)e[n]=(i[n]^V0[n%16])-t&255,t=i[n]+q0&255;return e}function Y0(i){for(let e=0;e<i.length;e++)i[e]^=X0[e%3];return i}var Jt=le*le;function $0(i,e,t,n,s){return i.length>=4&&i[0]===e&&i[1]===t&&i[2]===n&&i[3]===s}function Zd(i,e,t,n,s){return $0(i,e,t,n,s)?bo(i.subarray(4)):Mo(i)}function Qd(i){let e=Zd(i,77,65,80,1),t=2,n=e.slice(t,t+Jt);t+=Jt;let s=e.slice(t,t+Jt);t+=Jt;let r=e.slice(t,t+Jt);return{mapNumber:e[1],layer1:n,layer2:s,alpha:r}}function ec(i){let e=Y0(Zd(i,65,84,84,1)),t=new Uint16Array(Jt),n=e.length===Jt*2+4,s=new DataView(e.buffer,e.byteOffset,e.byteLength);for(let r=0;r<Jt;r++)t[r]=n?s.getUint16(4+r*2,!0):e[4+r];return t}var Gt={SAFEZONE:1,NOMOVE:4,NOGROUND:8,WATER:16},Co=4,j0=1080,K0=1.5,jd=54,J0=-500;function tc(i){let e=new Float32Array(Jt);if(i.length>=Co+jd+Jt*3){let n=Co+jd;for(let s=0;s<Jt;s++){let r=n+s*3;e[s]=(i[r+2]|i[r+1]<<8|i[r]<<16)+J0}return e}let t=Co+j0;for(let n=0;n<Jt;n++)e[n]=i[t+n]*K0;return e}var vo=30,Z0=vo+2;function nc(i){let e=Mo(i),t=new DataView(e.buffer,e.byteOffset,e.byteLength),n=e[0]>=1?Z0:vo,s=t.getInt16(2,!0),r=[],a=4;for(let o=0;o<s&&a+vo<=e.length;o++,a+=n)r.push({type:t.getInt16(a,!0),position:[t.getFloat32(a+2,!0),t.getFloat32(a+6,!0),t.getFloat32(a+10,!0)],angle:[t.getFloat32(a+14,!0),t.getFloat32(a+18,!0),t.getFloat32(a+22,!0)],scale:t.getFloat32(a+26,!0)});return{mapNumber:e[1],objects:r}}var Q0=10,Kd=12,eg=14,Ir=32,tg=16,ng=20,ig=8,sg=64;function Eo(i,e){let t=e;for(;t<e+Ir&&i[t]!==0;)t++;return new TextDecoder("latin1").decode(i.subarray(e,t))}function rg(i){if(i[0]!==66||i[1]!==77||i[2]!==68)throw new Error("Not a BMD file");let e=i[3];if(e===Q0)return i.subarray(4);if(e===Kd||e===eg){let t=new DataView(i.buffer,i.byteOffset,i.byteLength).getInt32(4,!0),n=i.subarray(8,8+t);return e===Kd?Mo(n):bo(n)}throw new Error(`BMD version ${e} is not supported yet`)}function ic(i){let e=rg(i),t=new DataView(e.buffer,e.byteOffset,e.byteLength),n=0,s=Eo(e,n);n+=Ir;let r=t.getInt16(n,!0);n+=2;let a=t.getInt16(n,!0);n+=2;let o=t.getInt16(n,!0);n+=2;let l=[];for(let h=0;h<r;h++){let u=t.getInt16(n,!0),p=t.getInt16(n+2,!0),x=t.getInt16(n+4,!0),g=t.getInt16(n+6,!0),m=t.getInt16(n+8,!0);n+=10;let f=[];for(let T=0;T<u;T++,n+=tg)f.push({node:t.getInt16(n,!0),position:[t.getFloat32(n+4,!0),t.getFloat32(n+8,!0),t.getFloat32(n+12,!0)]});let _=[];for(let T=0;T<p;T++,n+=ng)_.push({node:t.getInt16(n,!0),normal:[t.getFloat32(n+4,!0),t.getFloat32(n+8,!0),t.getFloat32(n+12,!0)]});let y=[];for(let T=0;T<x;T++,n+=ig)y.push([t.getFloat32(n,!0),t.getFloat32(n+4,!0)]);let M=[];for(let T=0;T<g;T++,n+=sg){let H={corners:t.getInt8(n),vertex:[],normal:[],texCoord:[]};for(let b=0;b<4;b++)H.vertex.push(t.getInt16(n+2+b*2,!0)),H.normal.push(t.getInt16(n+10+b*2,!0)),H.texCoord.push(t.getInt16(n+18+b*2,!0));M.push(H)}let B=Eo(e,n);n+=Ir,l.push({texture:m,textureName:B,vertices:f,normals:_,texCoords:y,triangles:M})}let d=[];for(let h=0;h<o;h++){let u=t.getInt16(n,!0),p=e[n+2]!==0;n+=3,p&&u>0&&(n+=u*12),d.push({numKeys:u,lockPositions:p})}let c=[];for(let h=0;h<a;h++){let u=e[n]!==0;if(n+=1,u){c.push({dummy:!0,parent:-1,frames:[]});continue}let p=Eo(e,n);n+=Ir;let x=t.getInt16(n,!0);n+=2;let g=[];for(let m=0;m<o;m++){let f=d[m].numKeys,_=new Float32Array(f*3),y=new Float32Array(f*3);for(let M=0;M<f*3;M++)_[M]=t.getFloat32(n+M*4,!0);n+=f*12;for(let M=0;M<f*3;M++)y[M]=t.getFloat32(n+M*4,!0);n+=f*12,g.push({positions:_,rotations:y})}c.push({dummy:!1,name:p,parent:x,frames:g})}return{name:s,meshes:l,actions:d,bones:c}}var Jd=2,ag=10,og=32;function Pr(i){let e=i[0],t=i[2],n=i[12]|i[13]<<8,s=i[14]|i[15]<<8,r=i[16],a=i[17];if(t!==Jd&&t!==ag)throw new Error(`TGA type ${t} is not supported`);let o=r/8,l=new Uint8Array(n*s*4),d=18+e,c=0,h=p=>{l[c]=i[p+2],l[c+1]=i[p+1],l[c+2]=i[p],l[c+3]=o===4?i[p+3]:255,c+=4},u=n*s*4;if(t===Jd)for(;c<u;)h(d),d+=o;else for(;c<u;){let p=i[d++],x=(p&127)+1;if(p&128){for(let g=0;g<x;g++)h(d);d+=o}else for(let g=0;g<x;g++)h(d),d+=o}return a&og||lg(l,n,s),{width:n,height:s,pixels:l}}function lg(i,e,t){let n=e*4,s=new Uint8Array(n);for(let r=0;r<t>>1;r++){let a=r*n,o=(t-1-r)*n;s.set(i.subarray(a,a+n)),i.copyWithin(a,o,o+n),i.set(s,o)}}var dg=["title","placeholder","aria-label","data-hint"];var zy={subtree:!0,childList:!0,characterData:!0,attributes:!0,attributeFilter:[...dg]};var sc='"DejaVu Sans"',rc="geometricPrecision";var Yy=Promise.resolve();async function ac(i,e={}){let t=e.waits??[250,1e3],n=e.withinMs??4e3,s=e.now??(()=>performance.now()),r=e.sleep??(o=>new Promise(l=>{setTimeout(l,o)})),a=s();for(let o=0;;o++)try{return await i()}catch(l){if(e.onFailure?.(),o>=t.length||s()-a+t[o]>n)throw l;await r(t[o])}}function oc(i=1500,e={}){let t=e.now??(()=>performance.now()),n=e.sleep??(o=>new Promise(l=>{setTimeout(l,o)})),s=Symbol("late"),r,a=!1;return{async wait(o,l){if(!l)return o;let d=l.then(async()=>{r??=t()+i;let h=r-t();return h>0&&await n(h),s}),c=await Promise.race([o,d]);return c!==s?c:(a=!0,null)},gaveUp:()=>a}}function lc(i=2e3,e=6e4,t=()=>performance.now()){let n=new Map;return{failed(s){let r=n.get(s),a=r?Math.min(r.waitMs*2,e):i;n.set(s,{waitMs:a,until:t()+a})},loaded(s){n.delete(s)},hasFailed:s=>n.has(s),mustWait:s=>t()<(n.get(s)?.until??0)}}function dc(i,e={}){let t=e.drainGapMs??50,n=e.drainStartDelayMs??100,s=e.keep??(()=>!0),r=e.schedule??((y,M)=>{setTimeout(y,M)}),a=new Map,o=new Map,l=new Map,d=[],c=!1,h=!1,u=!1,p=0,x=()=>{if(p===0)for(let y of d.splice(0))y()},g=y=>{h||u||c||p>0||o.size===0||(u=!0,r(()=>{u=!1,m()},y))},m=async()=>{if(!(h||c||p>0||o.size===0)){h=!0;try{for(;!c&&p===0&&o.size>0;){let y=o.entries().next();if(y.done)break;let[M,B]=y.value;o.delete(M),B.start(!1),await B.promise.catch(()=>{}),!c&&p===0&&o.size>0&&await new Promise(T=>r(T,t))}}finally{h=!1,!c&&p===0&&o.size>0&&g(t)}}},f=(y,M)=>{M&&p++;let B;try{B=i(y)}catch(H){B=Promise.reject(H)}let T={promise:void 0,isUrgent:M},A=B.then(H=>(!s(H)&&a.get(y)===A&&a.delete(y),l.get(y)===T&&l.delete(y),T.isUrgent&&(p--,x(),g(t)),H),H=>{throw a.get(y)===A&&a.delete(y),l.get(y)===T&&l.delete(y),T.isUrgent&&(p--,x(),g(t)),H});return T.promise=A,a.set(y,A),l.set(y,T),A},_=y=>{let M=l.get(y);!M||M.isUrgent||(M.isUrgent=!0,p++)};return{prepare(y,M=!1){if(o.has(y)&&(M||!c&&p===0)){let B=o.get(y);return o.delete(y),B.start(M),B.promise}if(M&&l.has(y))return _(y),l.get(y).promise;if(a.has(y))return a.get(y);if(!M&&(c||p>0)){let B,T,A=new Promise((H,b)=>{B=H,T=b});return a.set(y,A),o.set(y,{promise:A,start:H=>{let b=f(y,H);a.set(y,A),b.then(v=>{!s(v)&&a.get(y)===A&&a.delete(y),B(v)},v=>{a.get(y)===A&&a.delete(y),T(v)})}}),A}return f(y,M)},setDeferred(y){c=y,y||g(n)},hasActiveUrgent(){return p>0},waitForUrgent(){return p===0?Promise.resolve():new Promise(y=>d.push(y))},clearCache(){a.clear(),o.clear(),l.clear(),p=0,x()},pendingUrgentCount(){return p},queuedCount(){return o.size}}}function cc(i){return i.replace(/(?<![\w.-])([-+]?)(\d*\.?\d+)rem\b/g,(e,t,n)=>`calc(${t==="-"?"-":""}${n} * var(--rml-rem, 12px))`)}function uc(i){return i.replace(/calc\(100(v[hw]) - (\d+px)\)/g,"calc(100$1 / var(--root-scale, 1) - $2)")}function hc(i){return[...i.matchAll(/([\w-]+)\(([^()]*)\)\s*((?:border|padding|content)-box)?/g)].map(([,e,t,n])=>({kind:e,args:t,area:n??""}))}function pc(i,e){return i.replace(/^background:\s*|\s*;\s*$/g,"").replace(/,(?![^(]*\))/g,e?` ${e},`:",")+(e?` ${e}`:"")}function fc(i,e,t){let[n,s,r]=i;return`background: ${wt(n)} left top / ${e}px 100% no-repeat, ${wt(r)} right top / ${t}px 100% no-repeat, ${wt(s)} ${e}px top / calc(100% - ${e+t}px) 100% no-repeat;`}function wt(i){return i?`url("${i}")`:"none"}var Wi="/data/Interface/RmlUi",ug={classic:"legacy",legacy:null,modern:null};var hg="legacy",ps=new Map,ai=new Map,si=new Map,fs=null,pg=3e4,Ao=0,wo=lc(),Nr=new Map;function To(i){Ao++,wo.failed(i)}async function Sc(i,e=pg){let t=new AbortController,n=setTimeout(()=>t.abort(new Error(`Timed out fetching ${i}`)),e);try{return await fetch(i,{signal:t.signal})}finally{clearTimeout(n)}}async function Ur(i){if(!ps.has(i)){let e;e=(async()=>{try{let t=await Sc(i);if(t.status===404)return null;if(!t.ok)throw new Error(`HTTP ${t.status} fetching ${i}`);return await t.text()}catch(t){throw ps.get(i)===e&&ps.delete(i),t}})(),ps.set(i,e)}return ps.get(i)}function Ro(){let i=[];for(let e=hg;e;e=ug[e])i.push(e);return i}async function bc(i){for(let n of Ro()){let s=`${Wi}/themes/${n}/${i}.rml`,r=await Ur(s);if(r)return{url:s,text:r}}let e=`${Wi}/${i}.rml`,t=await Ur(e);if(!t)throw new Error(`Interface document ${i}.rml not found`);return{url:e,text:t}}async function fg(i,e){let t=new URL(i,`http://x${e}`).pathname,n=i.split("/").pop(),s=Ro().map(a=>`${Wi}/themes/${a}/${n}`),r=t===`${Wi}/${n}`?[...s,t]:[...new Set([t,...s,`${Wi}/${n}`])];for(let a of r){let o=await Ur(a);if(o)return{url:a,text:o}}return null}async function mg(){if(!fs){let i;i=(async()=>{try{let e={};for(let t of Ro().reverse()){let n=await Ur(`${Wi}/themes/${t}/tokens.ini`);for(let s of(n??"").split(/\r?\n/)){let r=s.match(/^\s*([\w-]+)\s*=\s*(.*?)\s*$/);r&&!s.trim().startsWith(";")&&(e[r[1]]=r[2])}}return e}catch(e){throw fs===i&&(fs=null),e}})(),fs=i}return fs}function Fr(i){return i.getContext("2d",{willReadFrequently:!0})}function xg(i){return i.length>=12&&i[0]===137&&i[1]===80&&i[2]===78&&i[3]===71&&i[4]===137&&i[5]===80&&i[6]===78&&i[7]===71&&i[8]===13&&i[9]===10&&i[10]===26&&i[11]===10?i.subarray(4):i.length>=8&&i[0]===137&&i[1]===80&&i[2]===78&&i[3]===71&&i[4]===13&&i[5]===10&&i[6]===26&&i[7]===10?i:null}async function Cc(i){if(!ai.has(i)){let e;e=(async()=>{let t;Nr.set(i,new Promise(n=>{t=n}));try{let n=await ac(async()=>{let a=await Sc(i);if(a.status===404)return null;if(!a.ok)throw new Error(`HTTP ${a.status} fetching ${i}`);return new Uint8Array(await a.arrayBuffer())},{onFailure:t});if(!n)return wo.loaded(i),null;let s=document.createElement("canvas"),r=xg(n);if(r){let a=await createImageBitmap(new Blob([new Uint8Array(r)],{type:"image/png"}));s.width=a.width,s.height=a.height,Fr(s).drawImage(a,0,0)}else if(n[0]===255&&n[1]===216){let a=await createImageBitmap(new Blob([n],{type:"image/jpeg"}));s.width=a.width,s.height=a.height,Fr(s).drawImage(a,0,0)}else{let{width:a,height:o,pixels:l}=Pr(n);s.width=a,s.height=o,Fr(s).putImageData(new ImageData(new Uint8ClampedArray(l.buffer,l.byteOffset,l.length),a,o),0,0)}return wo.loaded(i),s}catch(n){return ai.get(i)===e&&ai.delete(i),To(i),console.warn("Interface image",i,n),null}finally{Nr.delete(i)}})(),ai.set(i,e)}return ai.get(i)}var ri=new Map;async function gg(i,e){if(!ri.has(i)){let n;n=(async()=>{let s=await Cc(i);if(!s)return!ai.has(i)&&ri.get(i)===n&&ri.delete(i),null;let r=await new Promise(a=>s.toBlob(a,"image/png"));return r?{url:URL.createObjectURL(r),width:s.width,height:s.height}:(To(i),ri.get(i)===n&&ri.delete(i),null)})(),ri.set(i,n)}let t=ri.get(i);return e?e.wait(t,Nr.get(i)):t}function yg(i,e,t=!1){let[n,s,r,a]=e??[0,0,i.width,i.height];if(t&&n===0&&s===0&&r===i.width&&a===i.height)return`background: url("${i.url}") 0 0 repeat;`;let o=i.width/r*100,l=i.height/a*100,d=i.width===r?0:n/(i.width-r)*100,c=i.height===a?0:s/(i.height-a)*100;return`background: url("${i.url}") ${d.toFixed(4)}% ${c.toFixed(4)}% / ${o.toFixed(4)}% ${l.toFixed(4)}% no-repeat;`}async function Bo(i,e,t){let n=`${i}#${e?e.join(","):""}`;if(!si.has(n)){let r;r=(async()=>{let a=i?await Cc(i):null;if(!a)return i&&!ai.has(i)&&si.get(n)===r&&si.delete(n),null;let[o,l,d,c]=e??[0,0,a.width,a.height],h=document.createElement("canvas");h.width=Math.max(1,Math.round(d)),h.height=Math.max(1,Math.round(c)),Fr(h).drawImage(a,o,l,d,c,0,0,d,c);let u=await new Promise(p=>h.toBlob(p,"image/png"));return u?URL.createObjectURL(u):(i&&To(i),si.get(n)===r&&si.delete(n),null)})(),si.set(n,r)}let s=si.get(n);return t?t.wait(s,Nr.get(i??"")):s}var Sg=/^\.\.\/.*\.(tga|jpe?g)$/i;var Ec=i=>Number(String(i).replace(/px|dp/,""));function bg(i,e){let t=new Map,n=i.replace(/@spritesheet\s+[\w-]+\s*\{([^}]*)\}/g,(s,r)=>{let a=null,o=[];for(let l of r.split(";")){let[d,...c]=l.split(":");if(!d?.trim()||!c.length)continue;let h=c.join(":").trim();d.trim()==="src"?a=new URL(h.replace(/["']/g,""),`http://x${e}`).pathname:d.trim()!=="resolution"&&o.push([d.trim(),h.split(/\s+/).slice(0,4).map(Ec)])}for(let[l,d]of o)t.set(l,{src:a,rect:d});return""});return{sprites:t,rest:n}}function Cg(i,e,t){let n=i.get(e);return n?n.src??"":new URL(e,`http://x${t}`).pathname}async function mc(i){let e=i.trim().split(/\s+/),t=e[0].replace(/["']/g,""),n=this.sprites.get(t),s=Cg(this.sprites,t,this.sheetUrl),r=e.find(o=>o==="repeat-x"||o==="repeat-y"||o==="no-repeat");if(e.includes("cover")||r){let o=await Bo(s||null,n?.rect??null,this.limit);if(!o)return"background: none;";if(r)return`background: url("${o}") ${e.slice(e.indexOf(r)+1).join(" ")||"left top"} ${r};`;let l=e.slice(e.indexOf("cover")+1).filter(d=>d!=="flip-horizontal").join(" ")||"center center";return`background: url("${o}") ${l} / cover no-repeat;`}let a=await gg(s,this.limit);return a?yg(a,n?.rect,e.includes("tile")):"background: none;"}async function Eg(i,e,t){let[n,s]=i.split(",").map(M=>M.trim()),r=e.get(n),a=e.get(s);if(!r)return"";let o=await Bo(r.src,r.rect,t);if(!a)return`background: ${wt(o)} 0 0 / 100% 100% no-repeat;`;let[l,d,c,h]=r.rect,[u,p,x,g]=a.rect,m=p-d,f=u-l,_=l+c-(u+x),y=d+h-(p+g);return`border-style: solid; border-color: transparent; border-image: ${wt(o)} ${m} ${_} ${y} ${f} fill stretch; border-width: ${m}px ${_}px ${y}px ${f}px;`}async function xc(i,e,t,n){let s=e.split(",").map(o=>o.trim().split(/\s+/)[0]),r=await Promise.all(s.map(o=>{let l=t.get(o);return l?Bo(l.src,l.rect,n):null})),a=s.map(o=>t.get(o)?.rect??[0,0,0,0]);if(i==="tiled-horizontal"&&r.length>=3)return fc(r,a[0][2],a[2][2]);if(i==="tiled-box"&&r.length>=9){let[o,l,d,c,h,u,p,x,g]=r,[,,m,f]=a[0],[,,_,y]=a[8];return`background: ${wt(o)} left top no-repeat, ${wt(d)} right top no-repeat, ${wt(p)} left bottom no-repeat, ${wt(g)} right bottom no-repeat, ${wt(l)} ${m}px top / calc(100% - ${m+_}px) ${f}px no-repeat, ${wt(x)} ${m}px bottom / calc(100% - ${m+_}px) ${y}px no-repeat, ${wt(c)} left ${f}px / ${m}px calc(100% - ${f+y}px) no-repeat, ${wt(u)} right ${f}px / ${_}px calc(100% - ${f+y}px) no-repeat, ${wt(h)} ${m}px ${f}px / calc(100% - ${m+_}px) calc(100% - ${f+y}px) no-repeat;`}return r[0]?`background: ${wt(r[0])} 0 0 / 100% 100% no-repeat;`:""}async function gc(i,e,t){let n=[];i.replace(e,(a,...o)=>(n.push(t(a,...o)),""));let s=await Promise.all(n),r=0;return i.replace(e,()=>s[r++])}function vg(i,e){let t=Ec(i)||1;return`text-shadow: ${[[-t,0],[t,0],[0,-t],[0,t],[-t,-t],[t,t],[-t,t],[t,-t]].map(([n,s])=>`${n}px ${s}px 0 ${e}`).join(", ")};`}var _g=new Map;async function yc(i,e,t=new Map,n){let s=await mg(),r=i.replace(/\/\*[\s\S]*?\*\//g,""),a=bg(r,e);for(let[o,l]of a.sprites)t.set(o,l),_g.set(o,l);return r=a.rest.replace(/token\(([\w-]+)\)/g,(o,l)=>s[l]??"inherit").replace(/(\d)dp\b/g,"$1px"),r=uc(cc(r)).replace(/rgba\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+(?:\.\d+)?)\s*\)/g,(o,l,d,c,h)=>h.includes(".")?o:`rgba(${l}, ${d}, ${c}, ${(Number(h)/255).toFixed(3)})`).replace(/font-effect:\s*outline\(\s*([\d.]+px)\s+([^)]+)\)\s*;/g,(o,l,d)=>vg(l,d.trim())).replace(/font-effect:\s*shadow\(\s*([\d.-]+px)\s+([\d.-]+px)\s+([^)]+)\)\s*;/g,(o,l,d,c)=>`text-shadow: ${l} ${d} 0 ${c.trim()};`).replace(/font-effect:[^;]*;/g,"").replace(/image-color:\s*([^;]+);/g,"").replace(/tab-index:[^;]*;/g,"").replace(/drag:[^;]*;/g,"").replace(/nav[\w-]*:[^;]*;/g,""),r=await gc(r,/decorator:\s*([\w-]+)\(([^;()]*)\)\s*;/g,async(o,l,d)=>{if(l==="image"||l==="additive-image"){let c=await mc.call({sprites:t,sheetUrl:e,limit:n},d);return l==="additive-image"?`${c} mix-blend-mode: screen;`:c}return l==="ninepatch"?Eg(d,t,n):xc(l,d,t,n)}),r=await gc(r,/decorator:\s*([\w-]+\([^;]*)\s*;/g,async(o,l)=>{let c=(await Promise.all(hc(l).map(async({kind:h,args:u,area:p})=>{let x=h==="image"?await mc.call({sprites:t,sheetUrl:e,limit:n},u.replace("scale-none","no-repeat")):await xc(h,u,t,n);return/^background: (?!none;)/.test(x)?pc(x,p):""}))).filter(Boolean).join(", ");return c?`background: ${c};`:""}),r.replace(/decorator:\s*none\s*;/g,"background-image: none;")}var Mg=`
:host { all: initial; position: absolute; left: 0; top: 0; width: 0; height: 0; }
.rml-body { position: absolute; left: 0; top: 0; color: #fff; font-family: ${sc}, sans-serif; font-size: calc(12px * var(--hnmo-text-scale, 1)); line-height: 1.2; text-rendering: ${rc}; }
:where(.rml-body) :where(div, p, h1, h2, h3) { display: block; margin: 0; padding: 0; box-sizing: content-box; }
:where(.rml-body) :where(img) { display: block; }
:where(.rml-body) :where(img:not([src])) { visibility: hidden; }
:where(.rml-body) :where(.counter-scaled) { transform: scale(calc(1 / var(--root-scale, 1))); }
/* A stack's count gets no wider than its cell (fitOverflowingLines), so it doesn't touch the next cell's. */
.rml-body .item-count-text { right: 1px; width: calc(18px * var(--root-scale, 1)); text-align: right; }
:where(.rml-body) :where(button, input) { font: inherit; }
.rml-body .hidden { display: none !important; }
@media (pointer: coarse) and (max-height: 520px), (pointer: coarse) and (max-width: 820px) {
  .rml-body:not(.stage):not(.hud-board) #panel {
    max-width: calc((100vw - 16px) / var(--root-scale, 1));
    max-height: calc((100vh - 20px) / var(--root-scale, 1));
    overflow-x: hidden;
    overflow-y: auto;
  }
}
.rml-body.hnmo-modern-hud:not(.stage):not(.hud-board) #panel {
  max-width: calc((100vw - 16px) / var(--root-scale, 1));
  max-height: calc((100vh - 20px) / var(--root-scale, 1));
  overflow-x: hidden;
  overflow-y: auto;
}
/* A root the web scales as a whole (the 640x480 board stretched to the window, --board-scale): a
   .stage / .hud-board inside counter-scales its text by the whole scale, as on the desktop. */
.rml-body .stage { --root-scale: calc(var(--ui-scale, 1) * var(--board-scale, 1)); }
.rml-body .hud-board { --root-scale: calc(var(--hud-scale, 1) * var(--board-scale, 1)); }
`;async function Ag(i,e){let t=await bc(e),n=new DOMParser().parseFromString(t.text.replace(/&nbsp;/g,"&#160;").replace(/<\/?template\b[^>]*>/g,""),"text/html"),s=/<template\b[^>]*\bcontent="([^"]+)"/.exec(t.text)?.[1]??"content",r=n.getElementById(s);if(r){for(let a of[...i.body.childNodes])r.append(n.importNode(a,!0));for(let a of[...n.head.querySelectorAll("link")].reverse())a.setAttribute("href",new URL(a.getAttribute("href")??"",`http://x${t.url}`).pathname),i.head.prepend(i.importNode(a,!0));i.body.removeAttribute("template");for(let a of[...n.body.attributes])a.name==="class"?i.body.className=`${a.value} ${i.body.className}`.trim():i.body.hasAttribute(a.name)||i.body.setAttribute(a.name,a.value);i.body.replaceChildren(...[...n.body.childNodes].map(a=>i.importNode(a,!0)))}}var cS=dc(wg,{keep:i=>i.complete});async function wg(i){let e=Ao,t=oc(),{url:n,text:s}=await bc(i),r=new DOMParser().parseFromString(s.replace(/&nbsp;/g,"&#160;"),"text/html"),a=r.body.getAttribute("template");a&&await Ag(r,a);for(let u of r.querySelectorAll(".sharp-text > .text-fit.fit-line:only-child"))u.replaceWith(...u.childNodes);for(let u of r.querySelectorAll("img[src]")){let p=u.getAttribute("src")??"";Sg.test(p)&&(u.setAttribute("data-rml-src",p),u.removeAttribute("src"))}let o=[...r.querySelectorAll('link[type="text/rcss"], link[href$=".rcss"]')].map(u=>u.getAttribute("href")??""),l=new Map,d=await Promise.all(o.map(u=>fg(u,n))),c=[];for(let u of d)u&&c.push(await yc(u.text,u.url,l,t));for(let u of r.querySelectorAll("style"))c.push(await yc(u.textContent??"",n,l,t)),u.remove();let h=Mg+c.join(`
`).replace(/(^|[\s,}])body(?=[\s,{.#:[])/g,"$1.rml-body");return{xml:r,css:h,complete:!t.gaveUp()&&Ao===e}}var Or="s6",Rg=[];function oi(){return Or}function kr(i){Rg.push(i)}function Do(i){return Or==="s6"||Or==="classic"||!i.startsWith("/data/")||i.startsWith("/data/s9/")?i:`/data/${Or}/${i.slice(6)}`}var Bg="hnmo.chat.blocked",Dg="hnmo.chat.filter";function _c(i,e){try{let t=localStorage.getItem(i);return t===null?e:JSON.parse(t)}catch{return e}}var bS=new Set(_c(Bg,[]).map(i=>i.toLowerCase()));var Lg=["fuck","fucking","fucker","shit","bitch","cunt","dick","pussy","asshole","bastard","motherfucker","nigger","retard","whore","slut","\u0111\u1ECBt","\u0111\u1EE5","\u0111\xE9o","c\u1EB7c","l\u1ED3n","bu\u1ED3i","\u0111\u0129","\xF3c ch\xF3","m\u1EB9 m\xE0y","con m\u1EB9 m\xE0y","th\u1EB1ng ch\xF3","ch\xF3 ch\u1EBFt","s\xFAc v\u1EADt","\u0111m","\u0111mm","dmm","\u0111cm","dcm","\u0111cmm","dcmm","vcl","vkl","clm","cmm","\u0111km","dkm"],Ig=i=>i.replace(/[.*+?^${}()|[\]\\]/g,"\\$&"),Pg=[...Lg].sort((i,e)=>e.length-i.length),vc="A-Za-z0-9\xC0-\u1EF9\u0111\u0110",CS=new RegExp(`(^|[^${vc}])(${Pg.map(Ig).join("|")})(?=$|[^${vc}])`,"giu"),ES=_c(Dg,!0);var wS=new TextDecoder("utf-8"),TS=new TextEncoder;var di=8,Io=4,li=256,Mc=64,ms=di*Io;function Fg(i){let e=["TileGrass01","TileGrass02","TileGround01","TileGround02","TileGround03","TileWater01","TileWood01","TileRock01","TileRock02","TileRock03","TileRock04","TileRock05","TileRock06","TileRock07"];for(let t=1;t<=16;t++)e.push(`ExtTile${String(t).padStart(2,"0")}`);return e.map(t=>`${i}/${t}.jpg`)}async function Ac(i){try{let e=await pn(`/data/${i}`);return await createImageBitmap(new Blob([e],{type:"image/jpeg"}))}catch{return null}}async function Ng(i,e){let t=document.createElement("canvas");t.width=di*li,t.height=Io*li;let n=t.getContext("2d");n.fillStyle="#555",n.fillRect(0,0,t.width,t.height);let s=new Float32Array(ms).fill(Mc/li);(await Promise.all(i.slice(0,ms).map((o,l)=>e.has(l)?Ac(o):null))).forEach((o,l)=>{if(!o)return;let d=l%di*li,c=Math.floor(l/di)*li;n.drawImage(o,d,c,li,li),s[l]=Mc/o.width});let a=new xr(t);return a.flipY=!1,a.generateMipmaps=!1,a.minFilter=gt,{texture:a,scales:s}}async function wc(i){let e=await Ac(i),t=new Float32Array(le*le*3).fill(1);if(!e)return t;let n=document.createElement("canvas");n.width=n.height=le;let s=n.getContext("2d",{willReadFrequently:!0});s.drawImage(e,0,0,le,le);let{data:r}=s.getImageData(0,0,le,le);for(let a=0;a<le*le;a++)t[a*3]=r[a*4]/255,t[a*3+1]=r[a*4+1]/255,t[a*3+2]=r[a*4+2]/255;return t}function Lo(i,e){let t=new Mn(i,le,le,lo,Kt);return t.magFilter=t.minFilter=e?gt:lt,t.needsUpdate=!0,t}function Ug(i){let e=new Uint8Array(le*le*4);for(let n=0;n<le*le;n++)e[n*4]=i[n*3]*255,e[n*4+1]=i[n*3+1]*255,e[n*4+2]=i[n*3+2]*255,e[n*4+3]=255;let t=new Mn(e,le,le,yt);return t.magFilter=t.minFilter=gt,t.needsUpdate=!0,t}function Og(i){let e=le*le,t=new Float32Array(e*3),n=new Float32Array(e*2);for(let o=0;o<le;o++)for(let l=0;l<le;l++){let d=o*le+l;t.set([l*Be,o*Be,i[d]],d*3),n.set([l,o],d*2)}let s=new Uint32Array((le-1)*(le-1)*6),r=0;for(let o=0;o<le-1;o++)for(let l=0;l<le-1;l++){let d=o*le+l,c=d+1,h=d+le,u=h+1;s.set([d,c,u,d,u,h],r),r+=6}let a=new At;return a.setAttribute("position",new st(t,3)),a.setAttribute("cell",new st(n,2)),a.setIndex(new st(s,1)),a.computeBoundingSphere(),a}var xs=32;var kg=`
  attribute vec2 cell;
  varying vec2 vCell;
  varying float vDepth;
  void main() {
    vCell = cell;
    vec4 viewPosition = modelViewMatrix * vec4(position, 1.0);
    vDepth = -viewPosition.z;
    gl_Position = projectionMatrix * viewPosition;
  }
`,Hg=`
  uniform sampler2D atlas;
  uniform sampler2D layer1Map;
  uniform sampler2D layer2Map;
  uniform sampler2D alphaMap;
  uniform sampler2D lightMap;
  uniform float tileScale[${ms}];
  uniform vec3 dynamicLightAt[${xs}];
  uniform vec3 dynamicLightColor[${xs}];
  uniform int dynamicLightCount;
  uniform float brightness;
  uniform float holeTile;
  uniform vec3 fogColor;
  uniform float fogNear;
  uniform float fogFar;
  varying vec2 vCell;
  varying float vDepth;

  vec3 tileColor(float index, vec2 position) {
    int i = int(index);
    vec2 local = fract(position * tileScale[i]);
    vec2 slot = vec2(mod(index, ${di}.0), floor(index / ${di}.0));
    vec2 uv = (slot + 0.004 + local * 0.992) / vec2(${di}.0, ${Io}.0);
    return texture2D(atlas, uv).rgb;
  }

  void main() {
    vec2 cellUv = (floor(vCell) + 0.5) / ${le}.0;
    vec2 vertexUv = (vCell + 0.5) / ${le}.0;
    float layer1 = floor(texture2D(layer1Map, cellUv).r * 255.0 + 0.5);
    float layer2 = floor(texture2D(layer2Map, cellUv).r * 255.0 + 0.5);
    vec3 color = tileColor(min(layer1, ${ms-1}.0), vCell);
    float cover = layer1 == holeTile ? 0.0 : 1.0;
    if (layer2 < ${_o}.0) {
      float alpha = texture2D(alphaMap, vertexUv).r;
      color = mix(color, tileColor(min(layer2, ${ms-1}.0), vCell), alpha);
      cover = mix(cover, layer2 == holeTile ? 0.0 : 1.0, alpha);
    }
    if (cover < 0.5) discard;
    vec3 light = texture2D(lightMap, vertexUv).rgb;
    // AddTerrainLight: the effects' lights, (range - distance) / range of their colour, in cells.
    for (int i = 0; i < ${xs}; i++) {
      if (i >= dynamicLightCount) break;
      vec3 at = dynamicLightAt[i];
      float falloff = (at.z - distance(vCell, at.xy)) / at.z;
      if (falloff > 0.0) light += dynamicLightColor[i] * falloff;
    }
    color *= clamp(light, 0.0, 1.0) * brightness;
    float fog = smoothstep(fogNear, fogFar, vDepth);
    gl_FragColor = vec4(mix(color, fogColor, fog), 1.0);
    #include <colorspace_fragment>
  }
`;function Gg(i){let e=new Set(i.layer1);for(let t of i.layer2)t!==_o&&e.add(t);return e}async function Tc({worldDir:i,heights:e,mapping:t,light:n,fog:s,holeTile:r=-1}){let{texture:a,scales:o}=await Ng(Fg(i),Gg(t)),l=new an({vertexShader:kg,fragmentShader:Hg,uniforms:{atlas:{value:a},layer1Map:{value:Lo(t.layer1,!1)},layer2Map:{value:Lo(t.layer2,!1)},alphaMap:{value:Lo(t.alpha,!0)},lightMap:{value:Ug(n)},tileScale:{value:Array.from(o)},dynamicLightAt:{value:Array.from({length:xs},()=>new L)},dynamicLightColor:{value:Array.from({length:xs},()=>new L)},dynamicLightCount:{value:0},brightness:{value:1},holeTile:{value:r},fogColor:{value:s.color},fogNear:{value:s.near},fogFar:{value:s.far}}}),d=new tt(Og(e),l);return d.name="terrain",d}function Rc(i,e,t,n){let s=Math.min(Math.max(Math.round(e/Be),0),le-1),a=(Math.min(Math.max(Math.round(t/Be),0),le-1)*le+s)*3;return n.setRGB(i[a],i[a+1],i[a+2])}var Bc=new Set,zg=[],Dc=null;function Lc(i){Dc=i}function Hr(i){let e=i.map!==void 0?i.map:Dc,t=i.objectId??null,n=`${e??"none"}|${t??"none"}|${i.file.toLowerCase()}`;return Bc.has(n)?!1:(Bc.add(n),zg.push({map:e,objectId:t,file:i.file,kind:i.kind}),!0)}var Vg={0:"Lorencia",1:"Dungeon",2:"Devias",3:"Noria",4:"Lost Tower",6:"Arena",7:"Atlans",8:"Tarkan",9:"Devil Square",10:"Icarus",11:"Blood Castle",18:"Chaos Castle",24:"Kalima",30:"Valley of Loren",31:"Land of Trials",36:"Lost Kalima",33:"Aida",34:"Crywolf Fortress",37:"Kanturu",38:"Kanturu Relics",39:"Kanturu Refinery Tower",40:"Silent Map",41:"Barracks of Balgass",42:"Balgass Refuge",45:"Illusion Temple",51:"Elveland",56:"Swamp of Calmness",57:"Raklion",58:"Raklion Hatchery",62:"Santa Village",63:"Vulcanus",64:"Duel Arena",65:"Doppelganger",69:"Imperial Guardian",79:"Loren Market",80:"Karutan 1",81:"Karutan 2",91:"Acheron",95:"Debenter",98:"Illusion Temple League",100:"Uruk Mountain",102:"Tormented Square"},Ic=Object.keys(Vg).map(Number),Pc=[{maps:[12,13,14,15,16,17,52],name:"Blood Castle"},{maps:[19,20,21,22,23,53],name:"Chaos Castle"},{maps:[32],name:"Devil Square"},{maps:[45,46,47,48,49,50],name:"Illusion Temple"},{maps:[65,66,67,68],name:"Doppelganger"},{maps:[69,70,71,72],name:"Varka"},{maps:[25,26,27,28,29],name:"Kalima"},{maps:[92],name:"Acheron"},{maps:[96],name:"Debenter"},{maps:[97],name:"Chaos Castle Survival"},{maps:[99],name:"Illusion Temple League"},{maps:[101],name:"Uruk Mountain"}];var Wg={0:{types:[125,126],indoors:i=>i===4},2:{types:[81,82,96,98,99],indoors:i=>i===3||i>=10}},qg=Xg([[[0],[130,131,132,133]],[[1],[39,40,51,52,60]],[[2],[91,100]],[[3],[38]],[[4],[24,25]],[[6],[38]],[[7],[22,39]],[[8],[60,63,64,70,76,83]],[[10],Je(0,5)],[[...Je(11,17),52],[9,10]],[[...Je(18,23),53],[...Je(6,12),...Je(18,35)]],[[...Je(24,29),36],Je(35,40)],[[30],[0,11,37,41,...Je(42,48),...Je(52,54),66,67,68,69,...Je(71,76),88]],[[31],[1,3,42,44,45,53]],[[33,54],[56,57,58,59,60,62,63,67,70]],[[34],[57,71,72,73,74,77,78,81,82,83,84]],[[35],[2,3,5,6]],[[37,40],[37,59,60,61,62,81,82,83,97,107,108]],[[38],[...Je(45,56),65]],[[39],[1,11,32,...Je(45,53),57,58,70]],[[41,42],[2,3,5,6,58,59,60,...Je(85,93)]],[[...Je(45,50)],Je(70,79)],[[51],[0,54,...Je(58,62),...Je(133,147),...Je(149,155)]],[[55],[84,85,87,89]],[[56],[57,71,72,73,74,77,78]],[[57,58],[70,80]],[[62],[26,27,28]],[[63],Je(0,6)],[[64],[34,35,36]],[[65],[70,80,99,101]],[[66],[...Je(0,6),47,48]],[[67],[22,47,48]],[[68],[37,47,48,59,60,61,62,81,82,83,97,107,108]],[[...Je(69,74)],[79,80,82,83,84,85,86,129,130,131,132]],[[79],[54,55,56,57,58,67]],[[80,81],[113,114,115,116,118]],[[91,92],[38,54,55,56,57,69,80]],[[95,96],Je(56,67)],[[97],Je(6,12)],[[98,99],Je(70,79)],[[100,101],[27,...Je(87,94),105,106]],[[93],[...Je(13,17),39,40,...Je(54,56)]],[[94],[38,54]]]);function Je(i,e){return Array.from({length:e-i+1},(t,n)=>i+n)}function Xg(i){let e={};for(let[t,n]of i)for(let s of t)e[s]=[...new Set([...e[s]??[],...n])];return e}var Yg=[["Tree",0,13],["Grass",20,8],["Stone",30,5],["StoneStatue",40,3],["SteelStatue",43,1],["Tomb",44,3],["FireLight",50,2],["Bonfire",52,1],["DoungeonGate",55,1],["MerchantAnimal",56,2],["TreasureDrum",58,1],["TreasureChest",59,1],["Ship",60,1],["SteelWall",65,3],["SteelDoor",68,1],["StoneWall",69,6],["StoneMuWall",75,4],["Bridge",80,1],["Fence",81,4],["BridgeStone",85,1],["StreetLight",90,1],["Cannon",91,3],["Curtain",95,1],["Sign",96,2],["Carriage",98,4],["Straw",102,2],["Waterspout",105,1],["Well",106,4],["Hanging",110,1],["Stair",111,1],["House",115,5],["Tent",120,1],["HouseWall",121,6],["HouseEtc",127,3],["Light",130,3],["PoseBox",133,1],["Furniture",140,7],["Candle",150,1],["Beer",151,3]],$g=160,Po=Math.PI/180;function Fc(i,e){return`${i}${String(e).padStart(2,"0")}.bmd`}function Nc(i){let e=new Map;if(i===1)for(let[t,n,s]of Yg)for(let r=0;r<s;r++)e.set(n+r,Fc(t,r+1));else for(let t=0;t<$g;t++)e.set(t,Fc("Object",t+1));return e}var Uc=[{maps:[11,12,13,14,15,16,17,52],folder:12},{maps:[18,19,20,21,22,23,53,97],folder:19},{maps:[24,25,26,27,28,29,36],folder:25},{maps:[45,46,47,48,49,50],folder:47},{maps:[9,32],folder:10},{maps:[91,92],folder:92},{maps:[95,96],folder:96},{maps:[98,99],folder:99},{maps:[100,101],folder:101}];function Oc(i){return Uc.find(e=>e.maps.includes(i))?.folder??i+1}var GS=[...new Set([...Ic,...Uc.flatMap(i=>i.maps),...Pc.flatMap(i=>i.maps)])].sort((i,e)=>i-e);async function kc(i){let e=Oc(i),t=`World${e}`,[n,s,r,a,o]=await Promise.all([pn(`/data/${t}/EncTerrain${e}.map`),pn(`/data/${t}/EncTerrain${e}.att`),pn(`/data/${t}/EncTerrain${e}.obj`),pn(`/data/${t}/TerrainHeight.OZB`),wc(`${t}/TerrainLight.jpg`)]);return{mapNumber:i,worldNumber:e,dir:t,mapping:Qd(n),flags:ec(s),heights:tc(a),objects:nc(r).objects,light:o}}function jg(i){let[e,t,n]=i.position,s=new Nn(i.angle[0]*Po,i.angle[1]*Po,i.angle[2]*Po,"ZYX");return new Ke().compose(new L(e,t,n),new Mt().setFromEuler(s),new L(i.scale,i.scale,i.scale))}function Kg(i){return[i,"Item","Player","NPC","Monster","Skill"]}async function Jg(i,e,t,n,s,r){let a;try{a=await Gc(t,n)}catch(d){let c=`${t}/${n}`;return Hr({map:i,objectId:e,file:c,kind:"model"})&&console.warn("Model missing:",c,d.message),[]}let o=Wc(a,Vc(a,0,0)),l=new Ge;return Promise.all(o.map(async d=>{let c=await zc(Kg(t),d.textureName,{objectId:e}),h=new fr(d.geometry,c,s.length);return s.forEach((u,p)=>{h.setMatrixAt(p,jg(u)),Rc(r,u.position[0],u.position[1],l),l.setRGB(Math.max(l.r,.22),Math.max(l.g,.22),Math.max(l.b,.22)),h.setColorAt(p,l)}),h.computeBoundingSphere(),h.userData.model=n,h}))}function Zg(i){let e=Nc(i.worldNumber),t=new Map,n=qg[i.mapNumber];for(let s of i.objects)!e.has(s.type)||n?.includes(s.type)||(t.has(s.type)||t.set(s.type,[]),t.get(s.type).push(s));return t}var Qg=[45,46,47,48,49,50,98,99];function ey(i){return Qg.includes(i)?4:-1}async function Hc(i,e,t){Lc(i.mapNumber);let n=new Ot,s=await Tc({worldDir:i.dir,heights:i.heights,mapping:i.mapping,light:i.light,fog:e,holeTile:ey(i.mapNumber)});n.add(s);let r=Nc(i.worldNumber),a=Zg(i),o=`Object${i.worldNumber}`,l=Wg[i.mapNumber],d=l?{meshes:[],indoors:l.indoors,alpha:1}:null,c=0;return await Promise.all([...a].map(async([h,u])=>{let p=await Jg(i.mapNumber,h,o,r.get(h),u,i.light);if(p.forEach(x=>n.add(x)),d&&l?.types.includes(h))for(let x of p){let g=x.material;x.userData.baseLook={transparent:g.transparent,depthWrite:g.depthWrite,opacity:g.opacity},d.meshes.push(x)}t?.(++c/a.size)})),{group:n,terrain:s,indoorFade:d&&d.meshes.length?d:null}}var ty=new Map,ny=Promise.resolve(null);var iy=!0;kr(()=>{ty.clear(),ny=Promise.resolve(null),iy=!0});function sy(i=oi()){let e=i==="classic";return{season:i,isClassic:e,minimap:!0,cashShop:!e,muHelper:!e,masterLevel:!e,sdShield:!e,gens:!e,sockets:!e}}var ZS=sy();var qc=[1,.75,.65,.5],Xc=[24,30,60,120,144,0],Yc=[.6,.8,1],$c=["auto","modern","classic"],ln={renderScale:1,fpsCap:0,viewDistance:1,effects:!0,hideOtherPlayers:!1,hideWingsPets:!1,reducedEffects:!1};var eb=2560*1440;var tb={...ln};var nb=1e3/60;var ay="hnmo.settings";var oy=[75,80,90,100,125,150,175,200];var ly=["compressed","original"];var dy={quality:{...ln},textSize:1,uiSize:100,showFps:!0,textureQuality:"compressed",wakeLock:!1,hudMode:"auto",plainScreens:!1,groundNames:!1};function ci(i,e,t){return i.includes(e)?e:t}function cy(){let i={...dy,quality:{...ln}};try{let e=localStorage.getItem(ay);if(e===null)return i;let t=JSON.parse(e),n=t.quality??{};i.quality={renderScale:ci(qc,n.renderScale,ln.renderScale),fpsCap:ci(Xc,n.fpsCap,ln.fpsCap),viewDistance:ci(Yc,n.viewDistance,ln.viewDistance),effects:typeof n.effects=="boolean"?n.effects:ln.effects,hideOtherPlayers:typeof n.hideOtherPlayers=="boolean"?n.hideOtherPlayers:ln.hideOtherPlayers,hideWingsPets:typeof n.hideWingsPets=="boolean"?n.hideWingsPets:ln.hideWingsPets,reducedEffects:typeof n.reducedEffects=="boolean"?n.reducedEffects:ln.reducedEffects},i.textSize=ci([0,1,2],t.textSize,1),i.uiSize=ci(oy,t.uiSize,100),typeof t.showFps=="boolean"&&(i.showFps=t.showFps),i.textureQuality=ci(ly,t.textureQuality,"compressed"),typeof t.wakeLock=="boolean"?i.wakeLock=t.wakeLock:i.wakeLock=typeof window<"u"&&(window.matchMedia?.("(pointer: coarse)").matches??!1),i.hudMode=ci($c,t.hudMode,"auto"),i.plainScreens=t.plainScreens===!0,typeof t.groundNames=="boolean"&&(i.groundNames=t.groundNames)}catch{}return i}function jc(){return cy().textureQuality}var uy=0,hy=0,Kc=new Set;function Fo(i){let e=++uy;for(let n of Kc)n("start",e);let t=()=>{hy++;for(let n of Kc)n("done",e)};return i.then(t,t),i}var py=.25,ys=new Map,Ss=new Map,Jc=null,Gr="";function su(i){Gr=i.replace(/\/+$/,""),ys.clear(),Ss.clear(),bs.clear()}function ru(i){if(!i.startsWith("/data/"))return i;let e=Do(i);return Gr?`${Gr}${e}`:e}kr(()=>{ys.clear(),Ss.clear(),bs.clear()});async function pn(i){let e=ru(i);return ys.has(e)||ys.set(e,Fo(fetch(e).then(async t=>{if(!t.ok)throw new Error(`${t.status} ${e}`);return new Uint8Array(await t.arrayBuffer())}))),ys.get(e)}var bs=new Map;function Gc(i,e){let t=`/data/${i}/${e}`,n=bs.get(t);return n||(n=pn(t).then(ic),n.catch(()=>bs.delete(t)),bs.set(t,n)),n}var fy=/^(?:[RHSN]|DC|DT)+$/;function au(i){let e=i.toLowerCase(),t=e.endsWith(".tga");if(e==="mu_rgb_lights.jpg")return{isTga:t,additive:!0,hidden:!1};let n=i.indexOf("_"),s=n<0?"":i.slice(n+1,n+5).split(".")[0],r=fy.test(s)?s:"",a=e.startsWith("hair");return{isTga:t,additive:r.includes("R")&&!r.includes("N")&&!a,hidden:r.includes("H")}}async function my(i,e){let t=await pn(i);if(e){let{width:r,height:a,pixels:o}=Pr(t),l=new Mn(o,r,a,yt);return l.needsUpdate=!0,l}let n=await createImageBitmap(new Blob([t],{type:"image/jpeg"})),s=new It(n);return s.flipY=!1,s.needsUpdate=!0,s}async function Zc(i){if(!Jc)return null;let e=i.replace(/\.(ozj|ozt|ozp|jpe?g|tga|png)$/i,".ktx2");if(e===i)return null;try{let t=await Fo(fetch(ru(e)));if(!t.ok)return null;let n=URL.createObjectURL(await t.blob());try{let s=await Jc.loadAsync(n);return s.wrapS=s.wrapT=Ui,s.flipY=!1,s.needsUpdate=!0,s}finally{URL.revokeObjectURL(n)}}catch{return null}}function xy(i,e){let t=`/data/${i}/${e}`,n=jc(),s=`${n}:${t}`;if(!Ss.has(s)){let{isTga:r}=au(e),a=oi(),o=(async()=>{if(n==="compressed"&&!Cy(await ou(),i,e,a)){let l=await Zc(t);if(l)return l}try{let l=await my(t,r);return l.wrapS=l.wrapT=Ui,l.generateMipmaps=!0,l.minFilter=Zn,l.magFilter=gt,l}catch(l){if(n!=="compressed"){let d=await Zc(t);if(d)return d}throw l}})().catch(()=>null);Ss.set(s,o)}return Ss.get(s)}var No=null;function ou(){return No||(No=(async()=>{try{if(typeof fetch!="function")return null;let i=await fetch(`${Gr}/data/manifest.json`);if(!i.ok)return null;let e=await i.json();return Array.isArray(e.files)?new Set(e.files.filter(t=>typeof t=="string").map(t=>t.toLowerCase())):null}catch{return null}})()),No}var gy={".jpg":".ozj",".jpeg":".ozj",".tga":".ozt",".png":".ozp"};function yy(i,e,t){let n=`${e}/${t}`.replace(/\\/g,"/").toLowerCase();if(i.has(n))return!0;let s=n.lastIndexOf(".");if(s>=0){let r=n.slice(s),a=n.slice(0,s),o=gy[r];if(o&&i.has(a+o)||(o||r===".ozj"||r===".ozt"||r===".ozp")&&i.has(`${a}.ktx2`))return!0}return!1}var Sy=/^(world|object)(83|92|94|95|96|99|101|103)$/i;function lu(i,e){let t=/^s9\//i.test(i),n=[i];!t&&(e==="s9"||Sy.test(i))&&n.push(`s9/${i}`);let s=n[n.length-1];return/^s9\/item(\/|$)/i.test(s)&&n.push(`${s}/texture`),t&&n.push(i.slice(3)),n}function by(i,e,t,n){if(!i)return e;let s=e.filter(r=>lu(r,n).some(a=>yy(i,a,t)));return s.length>0?s:e}function Cy(i,e,t,n){if(!i)return!1;let s=lu(e,n).map(a=>`${a}/${t}`.replace(/\\/g,"/").toLowerCase().replace(/\.[^./]*$/,"")),r=a=>s.some(o=>a.some(l=>i.has(o+l)));return r([".ozj",".jpg",".jpeg"])&&r([".ozt",".tga"])}async function Ey(i,e,t){let n=Array.isArray(i)?i:[i],s=await ou();for(let a of by(s,n,e,oi())){let o=await xy(a,e);if(o)return o}let r=`${n[0]??""}/${e}`;return Hr({map:t?.map,objectId:t?.objectId,file:r,kind:"texture"})&&console.warn("Texture missing:",e,"in",n.join(", ")),null}var vy="hid";async function zc(i,e,{glow:t=!1,objectId:n}={}){let{isTga:s,additive:r,hidden:a}=au(e),o=t||r;if(a||e.startsWith(vy))return new Ht({visible:!1});let l=await Ey(i,e,{objectId:n}),d=new Ht({map:l,color:16777215,side:Ut});return l||d.color.set(8421504),o?Object.assign(d,{blending:$s,transparent:!0,depthWrite:!1}):s&&e.toLowerCase().includes("shadow")?Object.assign(d,{transparent:!0,depthWrite:!1}):s&&(d.alphaTest=py),d}var Uo=new Mt,Qc=new Mt,eu=new Nn(0,0,0,"ZYX"),gs=new L,tu=new L,_y=new L(1,1,1);function nu(i,e,t,n){let s=e*3;t.set(i.positions[s],i.positions[s+1],i.positions[s+2]),eu.set(i.rotations[s],i.rotations[s+1],i.rotations[s+2],"ZYX"),n.setFromEuler(eu)}function My(i,e){let t=i.actions[e]??i.actions[0],n=Math.max(1,t?.numKeys||1);return t?.lockPositions&&n>1?n-1:n}function Vc(i,e,t,n){let s=i.actions[e]?e:0,r=Math.max(1,i.actions[s]?.numKeys||1),a=My(i,s),o=i.actions[s]?.lockPositions===!0,l=Math.floor(t)%a,d=(l+1)%r,c=t-Math.floor(t),h=n||i.bones.map(()=>new Ke);return i.bones.forEach((u,p)=>{let x=h[p];if(u.dummy||!u.frames[s]||u.frames[s].positions.length===0)x.identity();else{let g=u.frames[s];nu(g,l,gs,Uo),nu(g,d,tu,Qc),gs.lerp(tu,c),Uo.slerp(Qc,c),p===0&&o&&gs.set(g.positions[0],g.positions[1],gs.z),x.compose(gs,Uo,_y)}u.parent>=0&&u.parent<p&&x.premultiply(h[u.parent])}),h}var iu=[[0,1,2],[0,2,3]];function Ay(i){let e=[],t=[],n=[],s=[],r=[];for(let a of i.triangles){let o=a.corners===4?iu:iu.slice(0,1);for(let l of o)for(let d of l){let c=i.vertices[a.vertex[d]];if(!c)continue;let h=i.texCoords[a.texCoord[d]]||[0,0],u=i.normals[a.normal[d]]||{node:c.node,normal:[0,0,1]};e.push(c.node),t.push(c.position[0],c.position[1],c.position[2]),n.push(u.node),s.push(u.normal[0],u.normal[1],u.normal[2]),r.push(h[0],h[1])}}return{nodes:Int16Array.from(e),local:Float32Array.from(t),normalNodes:Int16Array.from(n),localNormals:Float32Array.from(s),uvs:Float32Array.from(r)}}var fn=new L,wy=new Oe;function Ty(i,e,t){for(let n=0;n<i.nodes.length;n++){fn.set(i.local[n*3],i.local[n*3+1],i.local[n*3+2]);let s=e[i.nodes[n]];s&&fn.applyMatrix4(s),t[n*3]=fn.x,t[n*3+1]=fn.y,t[n*3+2]=fn.z}}function Ry(i,e,t){for(let n=0;n<i.normalNodes.length;n++){fn.set(i.localNormals[n*3],i.localNormals[n*3+1],i.localNormals[n*3+2]);let s=e[i.normalNodes[n]];s&&fn.applyMatrix3(wy.setFromMatrix4(s)),t[n*3]=fn.x,t[n*3+1]=fn.y,t[n*3+2]=fn.z}}function Wc(i,e){return i.meshes.map((t,n)=>{let s=Ay(t),r=new Float32Array(s.local.length),a=new Float32Array(s.localNormals.length);Ty(s,e,r),Ry(s,e,a);let o=new At;return o.setAttribute("position",new st(r,3)),o.setAttribute("normal",new st(a,3)),o.setAttribute("uv",new st(s.uvs,2)),o.computeBoundingSphere(),{geometry:o,skin:s,textureName:t.textureName,meshIndex:n}})}var tC=new Ke;var du={color:new Ge(1448224),near:1800,far:7600},By={safezone:Gt.SAFEZONE,blocked:Gt.NOMOVE,noground:Gt.NOGROUND,water:Gt.WATER,clear:0},Oo=new L(0,1250,1380),Xt=le*le;function Dy(i){let e=atob(i),t=new Uint8Array(Xt),n=Math.min(e.length,Xt);for(let s=0;s<n;s++)t[s]=e.charCodeAt(s);return t}function ko(i){let e="";for(let n=0;n<i.length;n+=32768)e+=String.fromCharCode(...i.subarray(n,n+32768));return btoa(e)}function Ly(i){let e=new At,t=new Float32Array(Xt*3);for(let a=0;a<le;a++)for(let o=0;o<le;o++){let l=a*le+o;t.set([o*Be,a*Be,i[l]],l*3)}let n=new Uint32Array((le-1)*(le-1)*6),s=0;for(let a=0;a<le-1;a++)for(let o=0;o<le-1;o++){let l=a*le+o,d=l+1,c=l+le,h=c+1;n.set([l,d,h,l,h,c],s),s+=6}e.setAttribute("position",new st(t,3)),e.setIndex(new st(n,1)),e.computeVertexNormals();let r=new yr({color:4544570,side:Ut});return new tt(e,r)}var Ho=class{host;dotNet;canvas;renderer=null;scene=new hr;root=new Ot;ambientLight=new Cr(16777215,.85);sunLight=new br(16774358,.9);camera;controls=null;raycaster=new Er;overlayGroup=new Ot;markerGroup=new Ot;objectPreviewGroup=new Ot;cursorMesh;world=null;fallbackMesh=null;raycastTarget=null;currentMapNumber=0;heights=new Float32Array(Xt);lightData=new Float32Array(Xt*3).fill(1);tileFlags=new Uint8Array(Xt);worldObjects=[];selectedObjectIndex=-1;objectsDirty=!1;lightsDirty=!1;lightBrushRgb=[1,.85,.55];lightBrushIntensity=.45;overlayBytes=new Uint8Array(Xt*4);overlayTexture;overlayMaterial;overlayMesh;tool="inspect";brushRadius=2;cameraMode="orbit";showOverlay=!0;overlayOpacity=.52;showSpawns=!0;showGates=!0;spawns=[];enterGates=[];exitGates=[];undoStack=[];redoStack=[];activeStroke=null;isPainting=!1;animId=0;resizeObserver=null;disposed=!1;constructor(e,t,n={}){this.host=e,this.dotNet=t,su(n.dataBaseUrl??"api/world-editor"),this.host.innerHTML="",this.canvas=document.createElement("canvas"),this.canvas.id="world-editor-canvas",this.canvas.style.width="100%",this.canvas.style.height="100%",this.canvas.style.display="block",this.canvas.style.touchAction="none",this.host.append(this.canvas),this.scene.background=du.color,this.scene.add(this.ambientLight),this.sunLight.position.set(16e3,22e3,14e3),this.scene.add(this.sunLight),this.root.rotation.x=-Math.PI/2,this.scene.add(this.root),this.camera=new Lt(35,16/9,10,22e3),this.focusTile(128,128);try{this.renderer=new ls({canvas:this.canvas,antialias:!0,preserveDrawingBuffer:!0}),this.renderer.outputColorSpace=sn,this.renderer.setPixelRatio(Math.min(window.devicePixelRatio||1,2))}catch(a){console.warn("WebGL unavailable in WorldEditor:",a)}this.renderer&&(this.controls=new Tr(this.camera,this.canvas),this.controls.enableDamping=!0,this.controls.dampingFactor=.08,this.controls.maxDistance=14e3,this.controls.minDistance=400,this.controls.target.set(128*Be,0,-128*Be),this.controls.update()),this.overlayTexture=new Mn(this.overlayBytes,le,le,yt),this.overlayTexture.magFilter=lt,this.overlayTexture.minFilter=lt,this.overlayTexture.needsUpdate=!0;let s=new os(le*Be,le*Be,1,1);s.translate(le*Be/2,le*Be/2,18),this.overlayMaterial=new Ht({map:this.overlayTexture,transparent:!0,opacity:this.overlayOpacity,depthWrite:!1,side:Ut}),this.overlayMesh=new tt(s,this.overlayMaterial),this.overlayGroup.add(this.overlayMesh),this.root.add(this.overlayGroup),this.root.add(this.markerGroup),this.root.add(this.objectPreviewGroup);let r=new At().setFromPoints([new L(-Be/2,-Be/2,24),new L(Be/2,-Be/2,24),new L(Be/2,Be/2,24),new L(-Be/2,Be/2,24)]);this.cursorMesh=new mr(r,new ds({color:16766287})),this.cursorMesh.visible=!1,this.root.add(this.cursorMesh),this.attachEvents(),this.resize(),this.startLoop()}async setMap(e,t,n,s,r){this.tileFlags=Dy(t),this.spawns=n??[],this.enterGates=s??[],this.exitGates=r??[],this.currentMapNumber=e,this.worldObjects=[],this.selectedObjectIndex=-1,this.objectsDirty=!1,this.lightsDirty=!1,this.undoStack.length=0,this.redoStack.length=0,this.world&&(this.root.remove(this.world.group),this.world=null),this.fallbackMesh&&(this.root.remove(this.fallbackMesh),this.fallbackMesh.geometry.dispose(),this.fallbackMesh=null);let a="terrain-attributes-fallback",o=0;try{let l=await kc(e);this.heights=l.heights,this.lightData=l.light,this.worldObjects=l.objects.map(d=>({type:d.type,position:[...d.position],angle:[...d.angle],scale:d.scale})),this.world=await Hc(l,du),this.root.add(this.world.group),this.raycastTarget=this.world.terrain,o=this.worldObjects.length,a="full-3d-world"}catch{this.heights=new Float32Array(Xt),this.lightData=new Float32Array(Xt*3).fill(1),this.fallbackMesh=Ly(this.heights),this.root.add(this.fallbackMesh),this.raycastTarget=this.fallbackMesh}return this.rebuildOverlayTexture(),this.rebuildMarkers(),this.rebuildObjectPreview(),this.notifyHistory(),{mode:a,objectCount:o}}setTool(e,t){this.tool=e,this.brushRadius=Math.max(1,Math.min(12,Math.round(t||1))),this.controls&&(this.controls.enabled=this.tool==="inspect")}setOverlayOptions(e,t,n,s){this.showOverlay=e,this.overlayOpacity=Math.max(.05,Math.min(1,t)),this.overlayGroup.visible=this.showOverlay,this.overlayMaterial.opacity=this.overlayOpacity,this.showSpawns=n,this.showGates=s,this.rebuildMarkers()}setCameraMode(e,t,n){this.cameraMode=e,this.focusTile(t??128,n??128)}focusTile(e,t){let n=Math.max(0,Math.min(le-1,Math.round(e))),s=Math.max(0,Math.min(le-1,Math.round(t))),r=n*Be,a=-s*Be,o=this.heights[s*le+n]||0;this.cameraMode==="player"?this.camera.position.set(r+Oo.x,o+Oo.y,a+Oo.z):this.camera.position.set(r+2400,o+3400,a+2800),this.controls?(this.controls.target.set(r,o,a),this.controls.update()):this.camera.lookAt(r,o,a)}updateEntities(e,t,n){this.spawns=e??[],this.enterGates=t??[],this.exitGates=n??[],this.rebuildMarkers()}paintAtTile(e,t,n,s){let r=n??this.tool,a=By[r];if(a===void 0)return 0;let o=Math.max(1,Math.min(12,Math.round(s??this.brushRadius))),l=this.activeStroke??new Map,d=o-1,c=0;for(let h=-d;h<=d;h++)for(let u=-d;u<=d;u++){if(o>2&&u*u+h*h>d*d+1)continue;let p=e+u,x=t+h;if(p<0||x<0||p>=le||x>=le)continue;let g=x*le+p,m=l.get(g)?.before??this.tileFlags[g],f=a;this.tileFlags[g]!==f&&(this.tileFlags[g]=f,l.set(g,{before:m,after:f}),c++)}return c>0&&(this.rebuildOverlayTexture(),this.activeStroke||this.pushStroke(l)),c}undo(){let e=this.undoStack.pop();if(!e)return!1;for(let t=0;t<e.indices.length;t++)this.tileFlags[e.indices[t]]=e.before[t];return this.redoStack.push(e),this.rebuildOverlayTexture(),this.notifyHistory(),!0}redo(){let e=this.redoStack.pop();if(!e)return!1;for(let t=0;t<e.indices.length;t++)this.tileFlags[e.indices[t]]=e.after[t];return this.undoStack.push(e),this.rebuildOverlayTexture(),this.notifyHistory(),!0}getTileFlagsBase64(){return ko(this.tileFlags)}getObjects(e=0,t=80){let n=Math.max(0,e),s=this.worldObjects.slice(n,n+t).map((r,a)=>({index:n+a,type:r.type,x:Math.round(r.position[0]),y:Math.round(r.position[1]),z:Math.round(r.position[2]),angleX:Math.round(r.angle[0]),angleY:Math.round(r.angle[1]),angleZ:Math.round(r.angle[2]),scale:Number(r.scale.toFixed(2))}));return{total:this.worldObjects.length,items:s}}addObject(e,t,n,s=1){let r=Math.max(0,Math.min(le-1,Math.round(t))),a=Math.max(0,Math.min(le-1,Math.round(n))),o=this.heights[a*le+r]||0;return this.worldObjects.push({type:Math.max(0,Math.round(e)),position:[(r+.5)*Be,(a+.5)*Be,o],angle:[0,0,0],scale:Math.max(.1,Math.min(10,s||1))}),this.objectsDirty=!0,this.selectedObjectIndex=this.worldObjects.length-1,this.rebuildObjectPreview(),this.selectedObjectIndex}selectObject(e){if(this.selectedObjectIndex=e>=0&&e<this.worldObjects.length?e:-1,this.rebuildObjectPreview(),this.selectedObjectIndex>=0){let t=this.worldObjects[this.selectedObjectIndex];this.focusTile(t.position[0]/Be,t.position[1]/Be)}}updateObjectTransform(e,t,n,s,r,a,o,l){let d=this.worldObjects[e];return d?(d.position=[t,n,s],d.angle=[r,a,o],d.scale=Math.max(.05,Math.min(20,l||1)),this.objectsDirty=!0,this.selectedObjectIndex=e,this.rebuildObjectPreview(),!0):!1}removeObject(e){return e<0||e>=this.worldObjects.length?!1:(this.worldObjects.splice(e,1),this.objectsDirty=!0,this.selectedObjectIndex>=this.worldObjects.length&&(this.selectedObjectIndex=this.worldObjects.length-1),this.rebuildObjectPreview(),!0)}getRawObjectsBase64(){if(!this.objectsDirty&&this.worldObjects.length===0)return null;let e=30,t=new Uint8Array(4+this.worldObjects.length*e);t[0]=0,t[1]=this.currentMapNumber&255;let n=new DataView(t.buffer);n.setInt16(2,this.worldObjects.length,!0);let s=4;for(let r of this.worldObjects)n.setInt16(s,r.type,!0),n.setFloat32(s+2,r.position[0],!0),n.setFloat32(s+6,r.position[1],!0),n.setFloat32(s+10,r.position[2],!0),n.setFloat32(s+14,r.angle[0],!0),n.setFloat32(s+18,r.angle[1],!0),n.setFloat32(s+22,r.angle[2],!0),n.setFloat32(s+26,r.scale,!0),s+=e;return ko(t)}setLightBrush(e,t){let n=new Ge(e||"#ffd98c");this.lightBrushRgb=[n.r,n.g,n.b],this.lightBrushIntensity=Math.max(.05,Math.min(1,t||.45))}setAmbientLight(e,t){this.ambientLight.color.set(e||"#ffffff"),this.ambientLight.intensity=Math.max(.1,Math.min(3,t||.85)),this.world?.terrain.material.uniforms.brightness&&(this.world.terrain.material.uniforms.brightness.value=this.ambientLight.intensity)}paintLightAtTile(e,t,n){let s=Math.max(1,Math.min(12,Math.round(n??this.brushRadius))),r=s-1,a=0,[o,l,d]=this.lightBrushRgb,c=this.lightBrushIntensity;for(let h=-r;h<=r;h++)for(let u=-r;u<=r;u++){let p=Math.hypot(u,h);if(s>2&&p>r+.5)continue;let x=e+u,g=t+h;if(x<0||g<0||x>=le||g>=le)continue;let m=s<=1?c:c*Math.max(.15,1-p/(r+1)),f=(g*le+x)*3;this.lightData[f]=Math.min(1,this.lightData[f]*(1-m)+o*m),this.lightData[f+1]=Math.min(1,this.lightData[f+1]*(1-m)+l*m),this.lightData[f+2]=Math.min(1,this.lightData[f+2]*(1-m)+d*m),a++}if(a>0){this.lightsDirty=!0;let h=this.world?.terrain.material.uniforms.lightMap?.value,u=h?.image?.data;if(h&&u instanceof Uint8Array){let p=u;for(let x=0;x<Xt;x++)p[x*4]=Math.round(this.lightData[x*3]*255),p[x*4+1]=Math.round(this.lightData[x*3+1]*255),p[x*4+2]=Math.round(this.lightData[x*3+2]*255),p[x*4+3]=255;h.needsUpdate=!0}}return a}getLightMapJpegBase64(e=!1){if(!e&&!this.lightsDirty)return null;let t=document.createElement("canvas");t.width=le,t.height=le;let n=t.getContext("2d");if(!n)return null;let s=n.createImageData(le,le);for(let o=0;o<Xt;o++)s.data[o*4]=Math.round(Math.max(0,Math.min(1,this.lightData[o*3]))*255),s.data[o*4+1]=Math.round(Math.max(0,Math.min(1,this.lightData[o*3+1]))*255),s.data[o*4+2]=Math.round(Math.max(0,Math.min(1,this.lightData[o*3+2]))*255),s.data[o*4+3]=255;n.putImageData(s,0,0);let r=t.toDataURL("image/jpeg",.92),a=r.indexOf(",");return a>=0?r.slice(a+1):null}captureMinimapRgba(e=256){let t=Math.max(128,Math.min(512,Math.round(e))),n=new Uint8Array(t*t*4);if(this.renderer){let o=this.overlayGroup.visible,l=this.markerGroup.visible,d=this.objectPreviewGroup.visible,c=this.cursorMesh.visible;this.overlayGroup.visible=!1,this.markerGroup.visible=!1,this.objectPreviewGroup.visible=!1,this.cursorMesh.visible=!1;let h=le*Be,u=new Hi(0,h,0,-h,10,2e4);u.position.set(0,1e4,0),u.lookAt(0,0,0),u.updateProjectionMatrix();let p=new rn(t,t,{format:yt,type:Kt}),x=this.renderer.getRenderTarget();this.renderer.setRenderTarget(p),this.renderer.render(this.scene,u);let g=new Uint8Array(t*t*4);this.renderer.readRenderTargetPixels(p,0,0,t,t,g),this.renderer.setRenderTarget(x),p.dispose();let m=t*4;for(let f=0;f<t;f++)n.set(g.subarray((t-1-f)*m,(t-f)*m),f*m);this.overlayGroup.visible=o,this.markerGroup.visible=l,this.objectPreviewGroup.visible=d,this.cursorMesh.visible=c}else for(let o=0;o<t;o++){let l=Math.floor(o/t*le);for(let d=0;d<t;d++){let c=Math.floor(d/t*le),h=l*le+c,u=(o*t+d)*4,p=this.tileFlags[h];p&Gt.WATER?(n[u]=48,n[u+1]=110,n[u+2]=190):p&Gt.SAFEZONE?(n[u]=170,n[u+1]=175,n[u+2]=185):p&Gt.NOMOVE?(n[u]=90,n[u+1]=55,n[u+2]=55):(n[u]=72,n[u+1]=128,n[u+2]=74),n[u+3]=255}}let s="",r=document.createElement("canvas");r.width=t,r.height=t;let a=r.getContext("2d");if(a){let o=a.createImageData(t,t);o.data.set(n),a.putImageData(o,0,0),s=r.toDataURL("image/png")}return{width:t,height:t,rgbaBase64:ko(n),previewDataUrl:s}}getStateSummary(){let e=0,t=0;for(let n=0;n<Xt;n++)this.tileFlags[n]&Gt.SAFEZONE&&e++,this.tileFlags[n]&Gt.NOMOVE&&t++;return{tool:this.tool,brushRadius:this.brushRadius,undoDepth:this.undoStack.length,redoDepth:this.redoStack.length,safezoneCount:e,blockedCount:t,objectCount:this.worldObjects.length,lightsDirty:this.lightsDirty,objectsDirty:this.objectsDirty}}rebuildObjectPreview(){for(;this.objectPreviewGroup.children.length>0;){let e=this.objectPreviewGroup.children.pop();e instanceof tt&&e.geometry.dispose()}if(this.selectedObjectIndex>=0&&this.selectedObjectIndex<this.worldObjects.length){let e=this.worldObjects[this.selectedObjectIndex],t=new tt(new hn(140*Math.max(.5,e.scale),140*Math.max(.5,e.scale),220*Math.max(.5,e.scale)),new Ht({color:16771584,wireframe:!0}));t.position.set(e.position[0],e.position[1],e.position[2]+90),t.rotation.set(e.angle[0]*(Math.PI/180),e.angle[1]*(Math.PI/180),e.angle[2]*(Math.PI/180),"ZYX"),this.objectPreviewGroup.add(t)}if(this.objectsDirty){let e=new Ht({color:16766287,wireframe:!0}),t=this.worldObjects.slice(-40);for(let n of t){let s=new tt(new hn(70*Math.max(.5,n.scale),70*Math.max(.5,n.scale),120*Math.max(.5,n.scale)),e);s.position.set(n.position[0],n.position[1],n.position[2]+60),this.objectPreviewGroup.add(s)}}}dispose(){this.disposed=!0,cancelAnimationFrame(this.animId),this.resizeObserver?.disconnect(),this.controls?.dispose(),this.overlayTexture.dispose(),this.overlayMaterial.dispose(),this.renderer?.dispose()}pushStroke(e){if(e.size===0)return;let t=[],n=[],s=[];for(let[r,a]of e)a.before!==a.after&&(t.push(r),n.push(a.before),s.push(a.after));t.length!==0&&(this.undoStack.push({indices:t,before:n,after:s}),this.undoStack.length>60&&this.undoStack.shift(),this.redoStack.length=0,this.notifyHistory())}notifyHistory(){this.dotNet?.invokeMethodAsync("OnHistoryChangedAsync",this.undoStack.length>0,this.redoStack.length>0).catch(()=>{})}rebuildOverlayTexture(){for(let e=0;e<Xt;e++){let t=this.tileFlags[e],n=e*4;t&Gt.NOMOVE?(this.overlayBytes[n]=210,this.overlayBytes[n+1]=60,this.overlayBytes[n+2]=60,this.overlayBytes[n+3]=210):t&Gt.NOGROUND?(this.overlayBytes[n]=20,this.overlayBytes[n+1]=20,this.overlayBytes[n+2]=24,this.overlayBytes[n+3]=230):t&Gt.WATER?(this.overlayBytes[n]=48,this.overlayBytes[n+1]=128,this.overlayBytes[n+2]=230,this.overlayBytes[n+3]=195):t&Gt.SAFEZONE?(this.overlayBytes[n]=215,this.overlayBytes[n+1]=220,this.overlayBytes[n+2]=230,this.overlayBytes[n+3]=185):(this.overlayBytes[n]=65,this.overlayBytes[n+1]=185,this.overlayBytes[n+2]=95,this.overlayBytes[n+3]=90)}this.overlayTexture.needsUpdate=!0}rebuildMarkers(){for(;this.markerGroup.children.length>0;){let e=this.markerGroup.children.pop();e instanceof tt&&e.geometry.dispose()}if(this.showSpawns){let e=new Ht({color:16750592,wireframe:!0});for(let t of this.spawns){let n=Math.max(1,t.x2-t.x1+1)*Be,s=Math.max(1,t.y2-t.y1+1)*Be,r=((t.x1+t.x2)/2+.5)*Be,a=((t.y1+t.y2)/2+.5)*Be,o=this.heights[Math.min(255,t.y1)*le+Math.min(255,t.x1)]+60,l=new tt(new hn(n,s,110),e);l.position.set(r,a,o),this.markerGroup.add(l)}}if(this.showGates){let e=new Ht({color:58879,wireframe:!1,transparent:!0,opacity:.72}),t=new Ht({color:11766015,wireframe:!1,transparent:!0,opacity:.72});for(let n of this.enterGates){let s=Math.max(1,n.x2-n.x1+1)*Be,r=Math.max(1,n.y2-n.y1+1)*Be,a=((n.x1+n.x2)/2+.5)*Be,o=((n.y1+n.y2)/2+.5)*Be,l=this.heights[Math.min(255,n.y1)*le+Math.min(255,n.x1)]+75,d=new tt(new hn(s,r,150),e);d.position.set(a,o,l),this.markerGroup.add(d)}for(let n of this.exitGates){let s=Math.max(1,n.x2-n.x1+1)*Be,r=Math.max(1,n.y2-n.y1+1)*Be,a=((n.x1+n.x2)/2+.5)*Be,o=((n.y1+n.y2)/2+.5)*Be,l=this.heights[Math.min(255,n.y1)*le+Math.min(255,n.x1)]+75,d=new tt(new gr(Math.max(s,r)*.4,Math.max(s,r)*.4,150,12),t);d.rotation.x=Math.PI/2,d.position.set(a,o,l),this.markerGroup.add(d)}}}pickTile(e,t){let n=this.raycastTarget??this.overlayMesh,s=this.canvas.getBoundingClientRect();if(s.width<=0||s.height<=0)return null;let r=new we((e-s.left)/s.width*2-1,-((t-s.top)/s.height)*2+1);this.raycaster.setFromCamera(r,this.camera);let a=this.raycaster.intersectObject(n,!1);if(a.length===0)return null;let o=this.root.worldToLocal(a[0].point.clone()),l=Math.floor(o.x/Be),d=Math.floor(o.y/Be);return l<0||d<0||l>=le||d>=le?null:{x:l,y:d}}attachEvents(){this.canvas.addEventListener("pointerdown",t=>{if(t.button!==0||this.tool==="inspect")return;let n=this.pickTile(t.clientX,t.clientY);if(n){if(this.tool==="spawn"||this.tool==="enterGate"||this.tool==="exitGate"||this.tool==="addObject"){this.dotNet?.invokeMethodAsync("OnTerrainPlaceRequestedAsync",n.x,n.y,this.tool).catch(()=>{});return}if(this.tool==="lightPaint"){this.isPainting=!0,this.paintLightAtTile(n.x,n.y),this.canvas.setPointerCapture(t.pointerId);return}this.isPainting=!0,this.activeStroke=new Map,this.paintAtTile(n.x,n.y),this.canvas.setPointerCapture(t.pointerId)}}),this.canvas.addEventListener("pointermove",t=>{let n=this.pickTile(t.clientX,t.clientY);if(n){let s=n.y*le+n.x,r=this.heights[s]||0;this.cursorMesh.visible=!0,this.cursorMesh.position.set((n.x+.5)*Be,(n.y+.5)*Be,r),this.cursorMesh.scale.setScalar(Math.max(1,this.brushRadius)),this.dotNet?.invokeMethodAsync("OnCursorMovedAsync",n.x,n.y,this.tileFlags[s],Math.round(r)).catch(()=>{}),this.isPainting&&(this.tool==="lightPaint"?this.paintLightAtTile(n.x,n.y):this.activeStroke&&this.paintAtTile(n.x,n.y))}else this.cursorMesh.visible=!1});let e=()=>{this.isPainting&&(this.isPainting=!1,this.activeStroke&&(this.pushStroke(this.activeStroke),this.activeStroke=null))};this.canvas.addEventListener("pointerup",e),this.canvas.addEventListener("pointercancel",e),typeof ResizeObserver<"u"&&(this.resizeObserver=new ResizeObserver(()=>this.resize()),this.resizeObserver.observe(this.host))}resize(){let e=Math.max(320,this.host.clientWidth||800),t=Math.max(240,this.host.clientHeight||520);this.camera.aspect=e/t,this.camera.updateProjectionMatrix(),this.renderer?.setSize(e,t,!1)}startLoop(){let e=()=>{this.disposed||(this.controls?.update(),this.renderer?.render(this.scene,this.camera),this.animId=requestAnimationFrame(e))};this.animId=requestAnimationFrame(e)}};function oC(i,e,t={}){return new Ho(i,e,t)}export{Ho as WorldEditorViewport,oC as createWorldEditor};
/*! Bundled license information:

three/build/three.module.js:
  (**
   * @license
   * Copyright 2010-2023 Three.js Authors
   * SPDX-License-Identifier: MIT
   *)
*/
