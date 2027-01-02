var Ao="160",li={LEFT:0,MIDDLE:1,RIGHT:2,ROTATE:0,DOLLY:1,PAN:2},ci={ROTATE:0,PAN:1,DOLLY_PAN:2,DOLLY_ROTATE:3},yh=0,El=1,bh=2;var Jc=1,Sh=2,En=3,Un=0,Ht=1,Ut=2;var Nn=0,Ui=1,sa=2,vl=3,_l=4,Ch=5,Qn=100,Eh=101,vh=102,Ml=103,wl=104,_h=200,Mh=201,wh=202,Ah=203,Ws=204,qs=205,Th=206,Rh=207,Bh=208,Lh=209,Dh=210,Ih=211,Ph=212,Fh=213,Nh=214,kh=0,Uh=1,Oh=2,oa=3,Hh=4,Gh=5,zh=6,Vh=7,To=0,Wh=1,qh=2,kn=0,Xh=1,$h=2,Yh=3,jh=4,Kh=5,Jh=6;var Zc=300,Gi=301,zi=302,Xs=303,$s=304,Fa=306,Vi=1e3,an=1001,Ys=1002,lt=1003,Al=1004;var ps=1005;var gt=1006,Zh=1007;var ri=1008;var Jt=1009,Qh=1010,ep=1011,Ro=1012,Qc=1013,Pn=1014,Fn=1015,ur=1016,ed=1017,td=1018,ti=1020,tp=1021,yt=1023,np=1024,ip=1025,ni=1026,Wi=1027,Bo=1028,nd=1029,rp=1030,id=1031,rd=1033,ms=33776,fs=33777,xs=33778,gs=33779,Tl=35840,Rl=35841,Bl=35842,Ll=35843,ad=36196,Dl=37492,Il=37496,Pl=37808,Fl=37809,Nl=37810,kl=37811,Ul=37812,Ol=37813,Hl=37814,Gl=37815,zl=37816,Vl=37817,Wl=37818,ql=37819,Xl=37820,$l=37821,ys=36492,Yl=36494,jl=36495,ap=36283,Kl=36284,Jl=36285,Zl=36286;var la=2300,ca=2301,bs=2302,Ql=2400,ec=2401,tc=2402;var sd=3e3,ii=3001,sp=3200,op=3201,od=0,lp=1,Kt="",St="srgb",sn="srgb-linear",Lo="display-p3",Na="display-p3-linear",da="linear",et="srgb",ua="rec709",ha="p3";var gi=7680;var nc=519,cp=512,dp=513,up=514,ld=515,hp=516,pp=517,mp=518,fp=519,ic=35044;var rc="300 es",js=1035,vn=2e3,pa=2001,hn=class{addEventListener(e,t){this._listeners===void 0&&(this._listeners={});let n=this._listeners;n[e]===void 0&&(n[e]=[]),n[e].indexOf(t)===-1&&n[e].push(t)}hasEventListener(e,t){if(this._listeners===void 0)return!1;let n=this._listeners;return n[e]!==void 0&&n[e].indexOf(t)!==-1}removeEventListener(e,t){if(this._listeners===void 0)return;let r=this._listeners[e];if(r!==void 0){let a=r.indexOf(t);a!==-1&&r.splice(a,1)}}dispatchEvent(e){if(this._listeners===void 0)return;let n=this._listeners[e.type];if(n!==void 0){e.target=this;let r=n.slice(0);for(let a=0,s=r.length;a<s;a++)r[a].call(this,e);e.target=null}}},Et=["00","01","02","03","04","05","06","07","08","09","0a","0b","0c","0d","0e","0f","10","11","12","13","14","15","16","17","18","19","1a","1b","1c","1d","1e","1f","20","21","22","23","24","25","26","27","28","29","2a","2b","2c","2d","2e","2f","30","31","32","33","34","35","36","37","38","39","3a","3b","3c","3d","3e","3f","40","41","42","43","44","45","46","47","48","49","4a","4b","4c","4d","4e","4f","50","51","52","53","54","55","56","57","58","59","5a","5b","5c","5d","5e","5f","60","61","62","63","64","65","66","67","68","69","6a","6b","6c","6d","6e","6f","70","71","72","73","74","75","76","77","78","79","7a","7b","7c","7d","7e","7f","80","81","82","83","84","85","86","87","88","89","8a","8b","8c","8d","8e","8f","90","91","92","93","94","95","96","97","98","99","9a","9b","9c","9d","9e","9f","a0","a1","a2","a3","a4","a5","a6","a7","a8","a9","aa","ab","ac","ad","ae","af","b0","b1","b2","b3","b4","b5","b6","b7","b8","b9","ba","bb","bc","bd","be","bf","c0","c1","c2","c3","c4","c5","c6","c7","c8","c9","ca","cb","cc","cd","ce","cf","d0","d1","d2","d3","d4","d5","d6","d7","d8","d9","da","db","dc","dd","de","df","e0","e1","e2","e3","e4","e5","e6","e7","e8","e9","ea","eb","ec","ed","ee","ef","f0","f1","f2","f3","f4","f5","f6","f7","f8","f9","fa","fb","fc","fd","fe","ff"],ac=1234567,or=Math.PI/180,hr=180/Math.PI;function Yi(){let i=Math.random()*4294967295|0,e=Math.random()*4294967295|0,t=Math.random()*4294967295|0,n=Math.random()*4294967295|0;return(Et[i&255]+Et[i>>8&255]+Et[i>>16&255]+Et[i>>24&255]+"-"+Et[e&255]+Et[e>>8&255]+"-"+Et[e>>16&15|64]+Et[e>>24&255]+"-"+Et[t&63|128]+Et[t>>8&255]+"-"+Et[t>>16&255]+Et[t>>24&255]+Et[n&255]+Et[n>>8&255]+Et[n>>16&255]+Et[n>>24&255]).toLowerCase()}function _t(i,e,t){return Math.max(e,Math.min(t,i))}function Do(i,e){return(i%e+e)%e}function xp(i,e,t,n,r){return n+(i-e)*(r-n)/(t-e)}function gp(i,e,t){return i!==e?(t-i)/(e-i):0}function lr(i,e,t){return(1-t)*i+t*e}function yp(i,e,t,n){return lr(i,e,1-Math.exp(-t*n))}function bp(i,e=1){return e-Math.abs(Do(i,e*2)-e)}function Sp(i,e,t){return i<=e?0:i>=t?1:(i=(i-e)/(t-e),i*i*(3-2*i))}function Cp(i,e,t){return i<=e?0:i>=t?1:(i=(i-e)/(t-e),i*i*i*(i*(i*6-15)+10))}function Ep(i,e){return i+Math.floor(Math.random()*(e-i+1))}function vp(i,e){return i+Math.random()*(e-i)}function _p(i){return i*(.5-Math.random())}function Mp(i){i!==void 0&&(ac=i);let e=ac+=1831565813;return e=Math.imul(e^e>>>15,e|1),e^=e+Math.imul(e^e>>>7,e|61),((e^e>>>14)>>>0)/4294967296}function wp(i){return i*or}function Ap(i){return i*hr}function Ks(i){return(i&i-1)===0&&i!==0}function Tp(i){return Math.pow(2,Math.ceil(Math.log(i)/Math.LN2))}function ma(i){return Math.pow(2,Math.floor(Math.log(i)/Math.LN2))}function Rp(i,e,t,n,r){let a=Math.cos,s=Math.sin,o=a(t/2),l=s(t/2),c=a((e+n)/2),d=s((e+n)/2),u=a((e-n)/2),h=s((e-n)/2),p=a((n-e)/2),x=s((n-e)/2);switch(r){case"XYX":i.set(o*d,l*u,l*h,o*c);break;case"YZY":i.set(l*h,o*d,l*u,o*c);break;case"ZXZ":i.set(l*u,l*h,o*d,o*c);break;case"XZX":i.set(o*d,l*x,l*p,o*c);break;case"YXY":i.set(l*p,o*d,l*x,o*c);break;case"ZYZ":i.set(l*x,l*p,o*d,o*c);break;default:console.warn("THREE.MathUtils: .setQuaternionFromProperEuler() encountered an unknown order: "+r)}}function Pi(i,e){switch(e.constructor){case Float32Array:return i;case Uint32Array:return i/4294967295;case Uint16Array:return i/65535;case Uint8Array:return i/255;case Int32Array:return Math.max(i/2147483647,-1);case Int16Array:return Math.max(i/32767,-1);case Int8Array:return Math.max(i/127,-1);default:throw new Error("Invalid component type.")}}function Lt(i,e){switch(e.constructor){case Float32Array:return i;case Uint32Array:return Math.round(i*4294967295);case Uint16Array:return Math.round(i*65535);case Uint8Array:return Math.round(i*255);case Int32Array:return Math.round(i*2147483647);case Int16Array:return Math.round(i*32767);case Int8Array:return Math.round(i*127);default:throw new Error("Invalid component type.")}}var cd={DEG2RAD:or,RAD2DEG:hr,generateUUID:Yi,clamp:_t,euclideanModulo:Do,mapLinear:xp,inverseLerp:gp,lerp:lr,damp:yp,pingpong:bp,smoothstep:Sp,smootherstep:Cp,randInt:Ep,randFloat:vp,randFloatSpread:_p,seededRandom:Mp,degToRad:wp,radToDeg:Ap,isPowerOfTwo:Ks,ceilPowerOfTwo:Tp,floorPowerOfTwo:ma,setQuaternionFromProperEuler:Rp,normalize:Lt,denormalize:Pi},Ae=class i{constructor(e=0,t=0){i.prototype.isVector2=!0,this.x=e,this.y=t}get width(){return this.x}set width(e){this.x=e}get height(){return this.y}set height(e){this.y=e}set(e,t){return this.x=e,this.y=t,this}setScalar(e){return this.x=e,this.y=e,this}setX(e){return this.x=e,this}setY(e){return this.y=e,this}setComponent(e,t){switch(e){case 0:this.x=t;break;case 1:this.y=t;break;default:throw new Error("index is out of range: "+e)}return this}getComponent(e){switch(e){case 0:return this.x;case 1:return this.y;default:throw new Error("index is out of range: "+e)}}clone(){return new this.constructor(this.x,this.y)}copy(e){return this.x=e.x,this.y=e.y,this}add(e){return this.x+=e.x,this.y+=e.y,this}addScalar(e){return this.x+=e,this.y+=e,this}addVectors(e,t){return this.x=e.x+t.x,this.y=e.y+t.y,this}addScaledVector(e,t){return this.x+=e.x*t,this.y+=e.y*t,this}sub(e){return this.x-=e.x,this.y-=e.y,this}subScalar(e){return this.x-=e,this.y-=e,this}subVectors(e,t){return this.x=e.x-t.x,this.y=e.y-t.y,this}multiply(e){return this.x*=e.x,this.y*=e.y,this}multiplyScalar(e){return this.x*=e,this.y*=e,this}divide(e){return this.x/=e.x,this.y/=e.y,this}divideScalar(e){return this.multiplyScalar(1/e)}applyMatrix3(e){let t=this.x,n=this.y,r=e.elements;return this.x=r[0]*t+r[3]*n+r[6],this.y=r[1]*t+r[4]*n+r[7],this}min(e){return this.x=Math.min(this.x,e.x),this.y=Math.min(this.y,e.y),this}max(e){return this.x=Math.max(this.x,e.x),this.y=Math.max(this.y,e.y),this}clamp(e,t){return this.x=Math.max(e.x,Math.min(t.x,this.x)),this.y=Math.max(e.y,Math.min(t.y,this.y)),this}clampScalar(e,t){return this.x=Math.max(e,Math.min(t,this.x)),this.y=Math.max(e,Math.min(t,this.y)),this}clampLength(e,t){let n=this.length();return this.divideScalar(n||1).multiplyScalar(Math.max(e,Math.min(t,n)))}floor(){return this.x=Math.floor(this.x),this.y=Math.floor(this.y),this}ceil(){return this.x=Math.ceil(this.x),this.y=Math.ceil(this.y),this}round(){return this.x=Math.round(this.x),this.y=Math.round(this.y),this}roundToZero(){return this.x=Math.trunc(this.x),this.y=Math.trunc(this.y),this}negate(){return this.x=-this.x,this.y=-this.y,this}dot(e){return this.x*e.x+this.y*e.y}cross(e){return this.x*e.y-this.y*e.x}lengthSq(){return this.x*this.x+this.y*this.y}length(){return Math.sqrt(this.x*this.x+this.y*this.y)}manhattanLength(){return Math.abs(this.x)+Math.abs(this.y)}normalize(){return this.divideScalar(this.length()||1)}angle(){return Math.atan2(-this.y,-this.x)+Math.PI}angleTo(e){let t=Math.sqrt(this.lengthSq()*e.lengthSq());if(t===0)return Math.PI/2;let n=this.dot(e)/t;return Math.acos(_t(n,-1,1))}distanceTo(e){return Math.sqrt(this.distanceToSquared(e))}distanceToSquared(e){let t=this.x-e.x,n=this.y-e.y;return t*t+n*n}manhattanDistanceTo(e){return Math.abs(this.x-e.x)+Math.abs(this.y-e.y)}setLength(e){return this.normalize().multiplyScalar(e)}lerp(e,t){return this.x+=(e.x-this.x)*t,this.y+=(e.y-this.y)*t,this}lerpVectors(e,t,n){return this.x=e.x+(t.x-e.x)*n,this.y=e.y+(t.y-e.y)*n,this}equals(e){return e.x===this.x&&e.y===this.y}fromArray(e,t=0){return this.x=e[t],this.y=e[t+1],this}toArray(e=[],t=0){return e[t]=this.x,e[t+1]=this.y,e}fromBufferAttribute(e,t){return this.x=e.getX(t),this.y=e.getY(t),this}rotateAround(e,t){let n=Math.cos(t),r=Math.sin(t),a=this.x-e.x,s=this.y-e.y;return this.x=a*n-s*r+e.x,this.y=a*r+s*n+e.y,this}random(){return this.x=Math.random(),this.y=Math.random(),this}*[Symbol.iterator](){yield this.x,yield this.y}},Ue=class i{constructor(e,t,n,r,a,s,o,l,c){i.prototype.isMatrix3=!0,this.elements=[1,0,0,0,1,0,0,0,1],e!==void 0&&this.set(e,t,n,r,a,s,o,l,c)}set(e,t,n,r,a,s,o,l,c){let d=this.elements;return d[0]=e,d[1]=r,d[2]=o,d[3]=t,d[4]=a,d[5]=l,d[6]=n,d[7]=s,d[8]=c,this}identity(){return this.set(1,0,0,0,1,0,0,0,1),this}copy(e){let t=this.elements,n=e.elements;return t[0]=n[0],t[1]=n[1],t[2]=n[2],t[3]=n[3],t[4]=n[4],t[5]=n[5],t[6]=n[6],t[7]=n[7],t[8]=n[8],this}extractBasis(e,t,n){return e.setFromMatrix3Column(this,0),t.setFromMatrix3Column(this,1),n.setFromMatrix3Column(this,2),this}setFromMatrix4(e){let t=e.elements;return this.set(t[0],t[4],t[8],t[1],t[5],t[9],t[2],t[6],t[10]),this}multiply(e){return this.multiplyMatrices(this,e)}premultiply(e){return this.multiplyMatrices(e,this)}multiplyMatrices(e,t){let n=e.elements,r=t.elements,a=this.elements,s=n[0],o=n[3],l=n[6],c=n[1],d=n[4],u=n[7],h=n[2],p=n[5],x=n[8],y=r[0],f=r[3],m=r[6],C=r[1],g=r[4],_=r[7],R=r[2],A=r[5],w=r[8];return a[0]=s*y+o*C+l*R,a[3]=s*f+o*g+l*A,a[6]=s*m+o*_+l*w,a[1]=c*y+d*C+u*R,a[4]=c*f+d*g+u*A,a[7]=c*m+d*_+u*w,a[2]=h*y+p*C+x*R,a[5]=h*f+p*g+x*A,a[8]=h*m+p*_+x*w,this}multiplyScalar(e){let t=this.elements;return t[0]*=e,t[3]*=e,t[6]*=e,t[1]*=e,t[4]*=e,t[7]*=e,t[2]*=e,t[5]*=e,t[8]*=e,this}determinant(){let e=this.elements,t=e[0],n=e[1],r=e[2],a=e[3],s=e[4],o=e[5],l=e[6],c=e[7],d=e[8];return t*s*d-t*o*c-n*a*d+n*o*l+r*a*c-r*s*l}invert(){let e=this.elements,t=e[0],n=e[1],r=e[2],a=e[3],s=e[4],o=e[5],l=e[6],c=e[7],d=e[8],u=d*s-o*c,h=o*l-d*a,p=c*a-s*l,x=t*u+n*h+r*p;if(x===0)return this.set(0,0,0,0,0,0,0,0,0);let y=1/x;return e[0]=u*y,e[1]=(r*c-d*n)*y,e[2]=(o*n-r*s)*y,e[3]=h*y,e[4]=(d*t-r*l)*y,e[5]=(r*a-o*t)*y,e[6]=p*y,e[7]=(n*l-c*t)*y,e[8]=(s*t-n*a)*y,this}transpose(){let e,t=this.elements;return e=t[1],t[1]=t[3],t[3]=e,e=t[2],t[2]=t[6],t[6]=e,e=t[5],t[5]=t[7],t[7]=e,this}getNormalMatrix(e){return this.setFromMatrix4(e).invert().transpose()}transposeIntoArray(e){let t=this.elements;return e[0]=t[0],e[1]=t[3],e[2]=t[6],e[3]=t[1],e[4]=t[4],e[5]=t[7],e[6]=t[2],e[7]=t[5],e[8]=t[8],this}setUvTransform(e,t,n,r,a,s,o){let l=Math.cos(a),c=Math.sin(a);return this.set(n*l,n*c,-n*(l*s+c*o)+s+e,-r*c,r*l,-r*(-c*s+l*o)+o+t,0,0,1),this}scale(e,t){return this.premultiply(Ss.makeScale(e,t)),this}rotate(e){return this.premultiply(Ss.makeRotation(-e)),this}translate(e,t){return this.premultiply(Ss.makeTranslation(e,t)),this}makeTranslation(e,t){return e.isVector2?this.set(1,0,e.x,0,1,e.y,0,0,1):this.set(1,0,e,0,1,t,0,0,1),this}makeRotation(e){let t=Math.cos(e),n=Math.sin(e);return this.set(t,-n,0,n,t,0,0,0,1),this}makeScale(e,t){return this.set(e,0,0,0,t,0,0,0,1),this}equals(e){let t=this.elements,n=e.elements;for(let r=0;r<9;r++)if(t[r]!==n[r])return!1;return!0}fromArray(e,t=0){for(let n=0;n<9;n++)this.elements[n]=e[n+t];return this}toArray(e=[],t=0){let n=this.elements;return e[t]=n[0],e[t+1]=n[1],e[t+2]=n[2],e[t+3]=n[3],e[t+4]=n[4],e[t+5]=n[5],e[t+6]=n[6],e[t+7]=n[7],e[t+8]=n[8],e}clone(){return new this.constructor().fromArray(this.elements)}},Ss=new Ue;function dd(i){for(let e=i.length-1;e>=0;--e)if(i[e]>=65535)return!0;return!1}function fa(i){return document.createElementNS("http://www.w3.org/1999/xhtml",i)}function Bp(){let i=fa("canvas");return i.style.display="block",i}var sc={};function cr(i){i in sc||(sc[i]=!0,console.warn(i))}var oc=new Ue().set(.8224621,.177538,0,.0331941,.9668058,0,.0170827,.0723974,.9105199),lc=new Ue().set(1.2249401,-.2249404,0,-.0420569,1.0420571,0,-.0196376,-.0786361,1.0982735),Fr={[sn]:{transfer:da,primaries:ua,toReference:i=>i,fromReference:i=>i},[St]:{transfer:et,primaries:ua,toReference:i=>i.convertSRGBToLinear(),fromReference:i=>i.convertLinearToSRGB()},[Na]:{transfer:da,primaries:ha,toReference:i=>i.applyMatrix3(lc),fromReference:i=>i.applyMatrix3(oc)},[Lo]:{transfer:et,primaries:ha,toReference:i=>i.convertSRGBToLinear().applyMatrix3(lc),fromReference:i=>i.applyMatrix3(oc).convertLinearToSRGB()}},Lp=new Set([sn,Na]),je={enabled:!0,_workingColorSpace:sn,get workingColorSpace(){return this._workingColorSpace},set workingColorSpace(i){if(!Lp.has(i))throw new Error(`Unsupported working color space, "${i}".`);this._workingColorSpace=i},convert:function(i,e,t){if(this.enabled===!1||e===t||!e||!t)return i;let n=Fr[e].toReference,r=Fr[t].fromReference;return r(n(i))},fromWorkingColorSpace:function(i,e){return this.convert(i,this._workingColorSpace,e)},toWorkingColorSpace:function(i,e){return this.convert(i,e,this._workingColorSpace)},getPrimaries:function(i){return Fr[i].primaries},getTransfer:function(i){return i===Kt?da:Fr[i].transfer}};function Oi(i){return i<.04045?i*.0773993808:Math.pow(i*.9478672986+.0521327014,2.4)}function Cs(i){return i<.0031308?i*12.92:1.055*Math.pow(i,.41666)-.055}var yi,xa=class{static getDataURL(e){if(/^data:/i.test(e.src)||typeof HTMLCanvasElement>"u")return e.src;let t;if(e instanceof HTMLCanvasElement)t=e;else{yi===void 0&&(yi=fa("canvas")),yi.width=e.width,yi.height=e.height;let n=yi.getContext("2d");e instanceof ImageData?n.putImageData(e,0,0):n.drawImage(e,0,0,e.width,e.height),t=yi}return t.width>2048||t.height>2048?(console.warn("THREE.ImageUtils.getDataURL: Image converted to jpg for performance reasons",e),t.toDataURL("image/jpeg",.6)):t.toDataURL("image/png")}static sRGBToLinear(e){if(typeof HTMLImageElement<"u"&&e instanceof HTMLImageElement||typeof HTMLCanvasElement<"u"&&e instanceof HTMLCanvasElement||typeof ImageBitmap<"u"&&e instanceof ImageBitmap){let t=fa("canvas");t.width=e.width,t.height=e.height;let n=t.getContext("2d");n.drawImage(e,0,0,e.width,e.height);let r=n.getImageData(0,0,e.width,e.height),a=r.data;for(let s=0;s<a.length;s++)a[s]=Oi(a[s]/255)*255;return n.putImageData(r,0,0),t}else if(e.data){let t=e.data.slice(0);for(let n=0;n<t.length;n++)t instanceof Uint8Array||t instanceof Uint8ClampedArray?t[n]=Math.floor(Oi(t[n]/255)*255):t[n]=Oi(t[n]);return{data:t,width:e.width,height:e.height}}else return console.warn("THREE.ImageUtils.sRGBToLinear(): Unsupported image type. No color space conversion applied."),e}},Dp=0,ga=class{constructor(e=null){this.isSource=!0,Object.defineProperty(this,"id",{value:Dp++}),this.uuid=Yi(),this.data=e,this.version=0}set needsUpdate(e){e===!0&&this.version++}toJSON(e){let t=e===void 0||typeof e=="string";if(!t&&e.images[this.uuid]!==void 0)return e.images[this.uuid];let n={uuid:this.uuid,url:""},r=this.data;if(r!==null){let a;if(Array.isArray(r)){a=[];for(let s=0,o=r.length;s<o;s++)r[s].isDataTexture?a.push(Es(r[s].image)):a.push(Es(r[s]))}else a=Es(r);n.url=a}return t||(e.images[this.uuid]=n),n}};function Es(i){return typeof HTMLImageElement<"u"&&i instanceof HTMLImageElement||typeof HTMLCanvasElement<"u"&&i instanceof HTMLCanvasElement||typeof ImageBitmap<"u"&&i instanceof ImageBitmap?xa.getDataURL(i):i.data?{data:Array.from(i.data),width:i.width,height:i.height,type:i.data.constructor.name}:(console.warn("THREE.Texture: Unable to serialize Texture."),{})}var Ip=0,Pt=class i extends hn{constructor(e=i.DEFAULT_IMAGE,t=i.DEFAULT_MAPPING,n=an,r=an,a=gt,s=ri,o=yt,l=Jt,c=i.DEFAULT_ANISOTROPY,d=Kt){super(),this.isTexture=!0,Object.defineProperty(this,"id",{value:Ip++}),this.uuid=Yi(),this.name="",this.source=new ga(e),this.mipmaps=[],this.mapping=t,this.channel=0,this.wrapS=n,this.wrapT=r,this.magFilter=a,this.minFilter=s,this.anisotropy=c,this.format=o,this.internalFormat=null,this.type=l,this.offset=new Ae(0,0),this.repeat=new Ae(1,1),this.center=new Ae(0,0),this.rotation=0,this.matrixAutoUpdate=!0,this.matrix=new Ue,this.generateMipmaps=!0,this.premultiplyAlpha=!1,this.flipY=!0,this.unpackAlignment=4,typeof d=="string"?this.colorSpace=d:(cr("THREE.Texture: Property .encoding has been replaced by .colorSpace."),this.colorSpace=d===ii?St:Kt),this.userData={},this.version=0,this.onUpdate=null,this.isRenderTargetTexture=!1,this.needsPMREMUpdate=!1}get image(){return this.source.data}set image(e=null){this.source.data=e}updateMatrix(){this.matrix.setUvTransform(this.offset.x,this.offset.y,this.repeat.x,this.repeat.y,this.rotation,this.center.x,this.center.y)}clone(){return new this.constructor().copy(this)}copy(e){return this.name=e.name,this.source=e.source,this.mipmaps=e.mipmaps.slice(0),this.mapping=e.mapping,this.channel=e.channel,this.wrapS=e.wrapS,this.wrapT=e.wrapT,this.magFilter=e.magFilter,this.minFilter=e.minFilter,this.anisotropy=e.anisotropy,this.format=e.format,this.internalFormat=e.internalFormat,this.type=e.type,this.offset.copy(e.offset),this.repeat.copy(e.repeat),this.center.copy(e.center),this.rotation=e.rotation,this.matrixAutoUpdate=e.matrixAutoUpdate,this.matrix.copy(e.matrix),this.generateMipmaps=e.generateMipmaps,this.premultiplyAlpha=e.premultiplyAlpha,this.flipY=e.flipY,this.unpackAlignment=e.unpackAlignment,this.colorSpace=e.colorSpace,this.userData=JSON.parse(JSON.stringify(e.userData)),this.needsUpdate=!0,this}toJSON(e){let t=e===void 0||typeof e=="string";if(!t&&e.textures[this.uuid]!==void 0)return e.textures[this.uuid];let n={metadata:{version:4.6,type:"Texture",generator:"Texture.toJSON"},uuid:this.uuid,name:this.name,image:this.source.toJSON(e).uuid,mapping:this.mapping,channel:this.channel,repeat:[this.repeat.x,this.repeat.y],offset:[this.offset.x,this.offset.y],center:[this.center.x,this.center.y],rotation:this.rotation,wrap:[this.wrapS,this.wrapT],format:this.format,internalFormat:this.internalFormat,type:this.type,colorSpace:this.colorSpace,minFilter:this.minFilter,magFilter:this.magFilter,anisotropy:this.anisotropy,flipY:this.flipY,generateMipmaps:this.generateMipmaps,premultiplyAlpha:this.premultiplyAlpha,unpackAlignment:this.unpackAlignment};return Object.keys(this.userData).length>0&&(n.userData=this.userData),t||(e.textures[this.uuid]=n),n}dispose(){this.dispatchEvent({type:"dispose"})}transformUv(e){if(this.mapping!==Zc)return e;if(e.applyMatrix3(this.matrix),e.x<0||e.x>1)switch(this.wrapS){case Vi:e.x=e.x-Math.floor(e.x);break;case an:e.x=e.x<0?0:1;break;case Ys:Math.abs(Math.floor(e.x)%2)===1?e.x=Math.ceil(e.x)-e.x:e.x=e.x-Math.floor(e.x);break}if(e.y<0||e.y>1)switch(this.wrapT){case Vi:e.y=e.y-Math.floor(e.y);break;case an:e.y=e.y<0?0:1;break;case Ys:Math.abs(Math.floor(e.y)%2)===1?e.y=Math.ceil(e.y)-e.y:e.y=e.y-Math.floor(e.y);break}return this.flipY&&(e.y=1-e.y),e}set needsUpdate(e){e===!0&&(this.version++,this.source.needsUpdate=!0)}get encoding(){return cr("THREE.Texture: Property .encoding has been replaced by .colorSpace."),this.colorSpace===St?ii:sd}set encoding(e){cr("THREE.Texture: Property .encoding has been replaced by .colorSpace."),this.colorSpace=e===ii?St:Kt}};Pt.DEFAULT_IMAGE=null;Pt.DEFAULT_MAPPING=Zc;Pt.DEFAULT_ANISOTROPY=1;var bt=class i{constructor(e=0,t=0,n=0,r=1){i.prototype.isVector4=!0,this.x=e,this.y=t,this.z=n,this.w=r}get width(){return this.z}set width(e){this.z=e}get height(){return this.w}set height(e){this.w=e}set(e,t,n,r){return this.x=e,this.y=t,this.z=n,this.w=r,this}setScalar(e){return this.x=e,this.y=e,this.z=e,this.w=e,this}setX(e){return this.x=e,this}setY(e){return this.y=e,this}setZ(e){return this.z=e,this}setW(e){return this.w=e,this}setComponent(e,t){switch(e){case 0:this.x=t;break;case 1:this.y=t;break;case 2:this.z=t;break;case 3:this.w=t;break;default:throw new Error("index is out of range: "+e)}return this}getComponent(e){switch(e){case 0:return this.x;case 1:return this.y;case 2:return this.z;case 3:return this.w;default:throw new Error("index is out of range: "+e)}}clone(){return new this.constructor(this.x,this.y,this.z,this.w)}copy(e){return this.x=e.x,this.y=e.y,this.z=e.z,this.w=e.w!==void 0?e.w:1,this}add(e){return this.x+=e.x,this.y+=e.y,this.z+=e.z,this.w+=e.w,this}addScalar(e){return this.x+=e,this.y+=e,this.z+=e,this.w+=e,this}addVectors(e,t){return this.x=e.x+t.x,this.y=e.y+t.y,this.z=e.z+t.z,this.w=e.w+t.w,this}addScaledVector(e,t){return this.x+=e.x*t,this.y+=e.y*t,this.z+=e.z*t,this.w+=e.w*t,this}sub(e){return this.x-=e.x,this.y-=e.y,this.z-=e.z,this.w-=e.w,this}subScalar(e){return this.x-=e,this.y-=e,this.z-=e,this.w-=e,this}subVectors(e,t){return this.x=e.x-t.x,this.y=e.y-t.y,this.z=e.z-t.z,this.w=e.w-t.w,this}multiply(e){return this.x*=e.x,this.y*=e.y,this.z*=e.z,this.w*=e.w,this}multiplyScalar(e){return this.x*=e,this.y*=e,this.z*=e,this.w*=e,this}applyMatrix4(e){let t=this.x,n=this.y,r=this.z,a=this.w,s=e.elements;return this.x=s[0]*t+s[4]*n+s[8]*r+s[12]*a,this.y=s[1]*t+s[5]*n+s[9]*r+s[13]*a,this.z=s[2]*t+s[6]*n+s[10]*r+s[14]*a,this.w=s[3]*t+s[7]*n+s[11]*r+s[15]*a,this}divideScalar(e){return this.multiplyScalar(1/e)}setAxisAngleFromQuaternion(e){this.w=2*Math.acos(e.w);let t=Math.sqrt(1-e.w*e.w);return t<1e-4?(this.x=1,this.y=0,this.z=0):(this.x=e.x/t,this.y=e.y/t,this.z=e.z/t),this}setAxisAngleFromRotationMatrix(e){let t,n,r,a,l=e.elements,c=l[0],d=l[4],u=l[8],h=l[1],p=l[5],x=l[9],y=l[2],f=l[6],m=l[10];if(Math.abs(d-h)<.01&&Math.abs(u-y)<.01&&Math.abs(x-f)<.01){if(Math.abs(d+h)<.1&&Math.abs(u+y)<.1&&Math.abs(x+f)<.1&&Math.abs(c+p+m-3)<.1)return this.set(1,0,0,0),this;t=Math.PI;let g=(c+1)/2,_=(p+1)/2,R=(m+1)/2,A=(d+h)/4,w=(u+y)/4,I=(x+f)/4;return g>_&&g>R?g<.01?(n=0,r=.707106781,a=.707106781):(n=Math.sqrt(g),r=A/n,a=w/n):_>R?_<.01?(n=.707106781,r=0,a=.707106781):(r=Math.sqrt(_),n=A/r,a=I/r):R<.01?(n=.707106781,r=.707106781,a=0):(a=Math.sqrt(R),n=w/a,r=I/a),this.set(n,r,a,t),this}let C=Math.sqrt((f-x)*(f-x)+(u-y)*(u-y)+(h-d)*(h-d));return Math.abs(C)<.001&&(C=1),this.x=(f-x)/C,this.y=(u-y)/C,this.z=(h-d)/C,this.w=Math.acos((c+p+m-1)/2),this}min(e){return this.x=Math.min(this.x,e.x),this.y=Math.min(this.y,e.y),this.z=Math.min(this.z,e.z),this.w=Math.min(this.w,e.w),this}max(e){return this.x=Math.max(this.x,e.x),this.y=Math.max(this.y,e.y),this.z=Math.max(this.z,e.z),this.w=Math.max(this.w,e.w),this}clamp(e,t){return this.x=Math.max(e.x,Math.min(t.x,this.x)),this.y=Math.max(e.y,Math.min(t.y,this.y)),this.z=Math.max(e.z,Math.min(t.z,this.z)),this.w=Math.max(e.w,Math.min(t.w,this.w)),this}clampScalar(e,t){return this.x=Math.max(e,Math.min(t,this.x)),this.y=Math.max(e,Math.min(t,this.y)),this.z=Math.max(e,Math.min(t,this.z)),this.w=Math.max(e,Math.min(t,this.w)),this}clampLength(e,t){let n=this.length();return this.divideScalar(n||1).multiplyScalar(Math.max(e,Math.min(t,n)))}floor(){return this.x=Math.floor(this.x),this.y=Math.floor(this.y),this.z=Math.floor(this.z),this.w=Math.floor(this.w),this}ceil(){return this.x=Math.ceil(this.x),this.y=Math.ceil(this.y),this.z=Math.ceil(this.z),this.w=Math.ceil(this.w),this}round(){return this.x=Math.round(this.x),this.y=Math.round(this.y),this.z=Math.round(this.z),this.w=Math.round(this.w),this}roundToZero(){return this.x=Math.trunc(this.x),this.y=Math.trunc(this.y),this.z=Math.trunc(this.z),this.w=Math.trunc(this.w),this}negate(){return this.x=-this.x,this.y=-this.y,this.z=-this.z,this.w=-this.w,this}dot(e){return this.x*e.x+this.y*e.y+this.z*e.z+this.w*e.w}lengthSq(){return this.x*this.x+this.y*this.y+this.z*this.z+this.w*this.w}length(){return Math.sqrt(this.x*this.x+this.y*this.y+this.z*this.z+this.w*this.w)}manhattanLength(){return Math.abs(this.x)+Math.abs(this.y)+Math.abs(this.z)+Math.abs(this.w)}normalize(){return this.divideScalar(this.length()||1)}setLength(e){return this.normalize().multiplyScalar(e)}lerp(e,t){return this.x+=(e.x-this.x)*t,this.y+=(e.y-this.y)*t,this.z+=(e.z-this.z)*t,this.w+=(e.w-this.w)*t,this}lerpVectors(e,t,n){return this.x=e.x+(t.x-e.x)*n,this.y=e.y+(t.y-e.y)*n,this.z=e.z+(t.z-e.z)*n,this.w=e.w+(t.w-e.w)*n,this}equals(e){return e.x===this.x&&e.y===this.y&&e.z===this.z&&e.w===this.w}fromArray(e,t=0){return this.x=e[t],this.y=e[t+1],this.z=e[t+2],this.w=e[t+3],this}toArray(e=[],t=0){return e[t]=this.x,e[t+1]=this.y,e[t+2]=this.z,e[t+3]=this.w,e}fromBufferAttribute(e,t){return this.x=e.getX(t),this.y=e.getY(t),this.z=e.getZ(t),this.w=e.getW(t),this}random(){return this.x=Math.random(),this.y=Math.random(),this.z=Math.random(),this.w=Math.random(),this}*[Symbol.iterator](){yield this.x,yield this.y,yield this.z,yield this.w}},Js=class extends hn{constructor(e=1,t=1,n={}){super(),this.isRenderTarget=!0,this.width=e,this.height=t,this.depth=1,this.scissor=new bt(0,0,e,t),this.scissorTest=!1,this.viewport=new bt(0,0,e,t);let r={width:e,height:t,depth:1};n.encoding!==void 0&&(cr("THREE.WebGLRenderTarget: option.encoding has been replaced by option.colorSpace."),n.colorSpace=n.encoding===ii?St:Kt),n=Object.assign({generateMipmaps:!1,internalFormat:null,minFilter:gt,depthBuffer:!0,stencilBuffer:!1,depthTexture:null,samples:0},n),this.texture=new Pt(r,n.mapping,n.wrapS,n.wrapT,n.magFilter,n.minFilter,n.format,n.type,n.anisotropy,n.colorSpace),this.texture.isRenderTargetTexture=!0,this.texture.flipY=!1,this.texture.generateMipmaps=n.generateMipmaps,this.texture.internalFormat=n.internalFormat,this.depthBuffer=n.depthBuffer,this.stencilBuffer=n.stencilBuffer,this.depthTexture=n.depthTexture,this.samples=n.samples}setSize(e,t,n=1){(this.width!==e||this.height!==t||this.depth!==n)&&(this.width=e,this.height=t,this.depth=n,this.texture.image.width=e,this.texture.image.height=t,this.texture.image.depth=n,this.dispose()),this.viewport.set(0,0,e,t),this.scissor.set(0,0,e,t)}clone(){return new this.constructor().copy(this)}copy(e){this.width=e.width,this.height=e.height,this.depth=e.depth,this.scissor.copy(e.scissor),this.scissorTest=e.scissorTest,this.viewport.copy(e.viewport),this.texture=e.texture.clone(),this.texture.isRenderTargetTexture=!0;let t=Object.assign({},e.texture.image);return this.texture.source=new ga(t),this.depthBuffer=e.depthBuffer,this.stencilBuffer=e.stencilBuffer,e.depthTexture!==null&&(this.depthTexture=e.depthTexture.clone()),this.samples=e.samples,this}dispose(){this.dispatchEvent({type:"dispose"})}},on=class extends Js{constructor(e=1,t=1,n={}){super(e,t,n),this.isWebGLRenderTarget=!0}},ya=class extends Pt{constructor(e=null,t=1,n=1,r=1){super(null),this.isDataArrayTexture=!0,this.image={data:e,width:t,height:n,depth:r},this.magFilter=lt,this.minFilter=lt,this.wrapR=an,this.generateMipmaps=!1,this.flipY=!1,this.unpackAlignment=1}};var Zs=class extends Pt{constructor(e=null,t=1,n=1,r=1){super(null),this.isData3DTexture=!0,this.image={data:e,width:t,height:n,depth:r},this.magFilter=lt,this.minFilter=lt,this.wrapR=an,this.generateMipmaps=!1,this.flipY=!1,this.unpackAlignment=1}};var Mt=class{constructor(e=0,t=0,n=0,r=1){this.isQuaternion=!0,this._x=e,this._y=t,this._z=n,this._w=r}static slerpFlat(e,t,n,r,a,s,o){let l=n[r+0],c=n[r+1],d=n[r+2],u=n[r+3],h=a[s+0],p=a[s+1],x=a[s+2],y=a[s+3];if(o===0){e[t+0]=l,e[t+1]=c,e[t+2]=d,e[t+3]=u;return}if(o===1){e[t+0]=h,e[t+1]=p,e[t+2]=x,e[t+3]=y;return}if(u!==y||l!==h||c!==p||d!==x){let f=1-o,m=l*h+c*p+d*x+u*y,C=m>=0?1:-1,g=1-m*m;if(g>Number.EPSILON){let R=Math.sqrt(g),A=Math.atan2(R,m*C);f=Math.sin(f*A)/R,o=Math.sin(o*A)/R}let _=o*C;if(l=l*f+h*_,c=c*f+p*_,d=d*f+x*_,u=u*f+y*_,f===1-o){let R=1/Math.sqrt(l*l+c*c+d*d+u*u);l*=R,c*=R,d*=R,u*=R}}e[t]=l,e[t+1]=c,e[t+2]=d,e[t+3]=u}static multiplyQuaternionsFlat(e,t,n,r,a,s){let o=n[r],l=n[r+1],c=n[r+2],d=n[r+3],u=a[s],h=a[s+1],p=a[s+2],x=a[s+3];return e[t]=o*x+d*u+l*p-c*h,e[t+1]=l*x+d*h+c*u-o*p,e[t+2]=c*x+d*p+o*h-l*u,e[t+3]=d*x-o*u-l*h-c*p,e}get x(){return this._x}set x(e){this._x=e,this._onChangeCallback()}get y(){return this._y}set y(e){this._y=e,this._onChangeCallback()}get z(){return this._z}set z(e){this._z=e,this._onChangeCallback()}get w(){return this._w}set w(e){this._w=e,this._onChangeCallback()}set(e,t,n,r){return this._x=e,this._y=t,this._z=n,this._w=r,this._onChangeCallback(),this}clone(){return new this.constructor(this._x,this._y,this._z,this._w)}copy(e){return this._x=e.x,this._y=e.y,this._z=e.z,this._w=e.w,this._onChangeCallback(),this}setFromEuler(e,t=!0){let n=e._x,r=e._y,a=e._z,s=e._order,o=Math.cos,l=Math.sin,c=o(n/2),d=o(r/2),u=o(a/2),h=l(n/2),p=l(r/2),x=l(a/2);switch(s){case"XYZ":this._x=h*d*u+c*p*x,this._y=c*p*u-h*d*x,this._z=c*d*x+h*p*u,this._w=c*d*u-h*p*x;break;case"YXZ":this._x=h*d*u+c*p*x,this._y=c*p*u-h*d*x,this._z=c*d*x-h*p*u,this._w=c*d*u+h*p*x;break;case"ZXY":this._x=h*d*u-c*p*x,this._y=c*p*u+h*d*x,this._z=c*d*x+h*p*u,this._w=c*d*u-h*p*x;break;case"ZYX":this._x=h*d*u-c*p*x,this._y=c*p*u+h*d*x,this._z=c*d*x-h*p*u,this._w=c*d*u+h*p*x;break;case"YZX":this._x=h*d*u+c*p*x,this._y=c*p*u+h*d*x,this._z=c*d*x-h*p*u,this._w=c*d*u-h*p*x;break;case"XZY":this._x=h*d*u-c*p*x,this._y=c*p*u-h*d*x,this._z=c*d*x+h*p*u,this._w=c*d*u+h*p*x;break;default:console.warn("THREE.Quaternion: .setFromEuler() encountered an unknown order: "+s)}return t===!0&&this._onChangeCallback(),this}setFromAxisAngle(e,t){let n=t/2,r=Math.sin(n);return this._x=e.x*r,this._y=e.y*r,this._z=e.z*r,this._w=Math.cos(n),this._onChangeCallback(),this}setFromRotationMatrix(e){let t=e.elements,n=t[0],r=t[4],a=t[8],s=t[1],o=t[5],l=t[9],c=t[2],d=t[6],u=t[10],h=n+o+u;if(h>0){let p=.5/Math.sqrt(h+1);this._w=.25/p,this._x=(d-l)*p,this._y=(a-c)*p,this._z=(s-r)*p}else if(n>o&&n>u){let p=2*Math.sqrt(1+n-o-u);this._w=(d-l)/p,this._x=.25*p,this._y=(r+s)/p,this._z=(a+c)/p}else if(o>u){let p=2*Math.sqrt(1+o-n-u);this._w=(a-c)/p,this._x=(r+s)/p,this._y=.25*p,this._z=(l+d)/p}else{let p=2*Math.sqrt(1+u-n-o);this._w=(s-r)/p,this._x=(a+c)/p,this._y=(l+d)/p,this._z=.25*p}return this._onChangeCallback(),this}setFromUnitVectors(e,t){let n=e.dot(t)+1;return n<Number.EPSILON?(n=0,Math.abs(e.x)>Math.abs(e.z)?(this._x=-e.y,this._y=e.x,this._z=0,this._w=n):(this._x=0,this._y=-e.z,this._z=e.y,this._w=n)):(this._x=e.y*t.z-e.z*t.y,this._y=e.z*t.x-e.x*t.z,this._z=e.x*t.y-e.y*t.x,this._w=n),this.normalize()}angleTo(e){return 2*Math.acos(Math.abs(_t(this.dot(e),-1,1)))}rotateTowards(e,t){let n=this.angleTo(e);if(n===0)return this;let r=Math.min(1,t/n);return this.slerp(e,r),this}identity(){return this.set(0,0,0,1)}invert(){return this.conjugate()}conjugate(){return this._x*=-1,this._y*=-1,this._z*=-1,this._onChangeCallback(),this}dot(e){return this._x*e._x+this._y*e._y+this._z*e._z+this._w*e._w}lengthSq(){return this._x*this._x+this._y*this._y+this._z*this._z+this._w*this._w}length(){return Math.sqrt(this._x*this._x+this._y*this._y+this._z*this._z+this._w*this._w)}normalize(){let e=this.length();return e===0?(this._x=0,this._y=0,this._z=0,this._w=1):(e=1/e,this._x=this._x*e,this._y=this._y*e,this._z=this._z*e,this._w=this._w*e),this._onChangeCallback(),this}multiply(e){return this.multiplyQuaternions(this,e)}premultiply(e){return this.multiplyQuaternions(e,this)}multiplyQuaternions(e,t){let n=e._x,r=e._y,a=e._z,s=e._w,o=t._x,l=t._y,c=t._z,d=t._w;return this._x=n*d+s*o+r*c-a*l,this._y=r*d+s*l+a*o-n*c,this._z=a*d+s*c+n*l-r*o,this._w=s*d-n*o-r*l-a*c,this._onChangeCallback(),this}slerp(e,t){if(t===0)return this;if(t===1)return this.copy(e);let n=this._x,r=this._y,a=this._z,s=this._w,o=s*e._w+n*e._x+r*e._y+a*e._z;if(o<0?(this._w=-e._w,this._x=-e._x,this._y=-e._y,this._z=-e._z,o=-o):this.copy(e),o>=1)return this._w=s,this._x=n,this._y=r,this._z=a,this;let l=1-o*o;if(l<=Number.EPSILON){let p=1-t;return this._w=p*s+t*this._w,this._x=p*n+t*this._x,this._y=p*r+t*this._y,this._z=p*a+t*this._z,this.normalize(),this}let c=Math.sqrt(l),d=Math.atan2(c,o),u=Math.sin((1-t)*d)/c,h=Math.sin(t*d)/c;return this._w=s*u+this._w*h,this._x=n*u+this._x*h,this._y=r*u+this._y*h,this._z=a*u+this._z*h,this._onChangeCallback(),this}slerpQuaternions(e,t,n){return this.copy(e).slerp(t,n)}random(){let e=Math.random(),t=Math.sqrt(1-e),n=Math.sqrt(e),r=2*Math.PI*Math.random(),a=2*Math.PI*Math.random();return this.set(t*Math.cos(r),n*Math.sin(a),n*Math.cos(a),t*Math.sin(r))}equals(e){return e._x===this._x&&e._y===this._y&&e._z===this._z&&e._w===this._w}fromArray(e,t=0){return this._x=e[t],this._y=e[t+1],this._z=e[t+2],this._w=e[t+3],this._onChangeCallback(),this}toArray(e=[],t=0){return e[t]=this._x,e[t+1]=this._y,e[t+2]=this._z,e[t+3]=this._w,e}fromBufferAttribute(e,t){return this._x=e.getX(t),this._y=e.getY(t),this._z=e.getZ(t),this._w=e.getW(t),this._onChangeCallback(),this}toJSON(){return this.toArray()}_onChange(e){return this._onChangeCallback=e,this}_onChangeCallback(){}*[Symbol.iterator](){yield this._x,yield this._y,yield this._z,yield this._w}},D=class i{constructor(e=0,t=0,n=0){i.prototype.isVector3=!0,this.x=e,this.y=t,this.z=n}set(e,t,n){return n===void 0&&(n=this.z),this.x=e,this.y=t,this.z=n,this}setScalar(e){return this.x=e,this.y=e,this.z=e,this}setX(e){return this.x=e,this}setY(e){return this.y=e,this}setZ(e){return this.z=e,this}setComponent(e,t){switch(e){case 0:this.x=t;break;case 1:this.y=t;break;case 2:this.z=t;break;default:throw new Error("index is out of range: "+e)}return this}getComponent(e){switch(e){case 0:return this.x;case 1:return this.y;case 2:return this.z;default:throw new Error("index is out of range: "+e)}}clone(){return new this.constructor(this.x,this.y,this.z)}copy(e){return this.x=e.x,this.y=e.y,this.z=e.z,this}add(e){return this.x+=e.x,this.y+=e.y,this.z+=e.z,this}addScalar(e){return this.x+=e,this.y+=e,this.z+=e,this}addVectors(e,t){return this.x=e.x+t.x,this.y=e.y+t.y,this.z=e.z+t.z,this}addScaledVector(e,t){return this.x+=e.x*t,this.y+=e.y*t,this.z+=e.z*t,this}sub(e){return this.x-=e.x,this.y-=e.y,this.z-=e.z,this}subScalar(e){return this.x-=e,this.y-=e,this.z-=e,this}subVectors(e,t){return this.x=e.x-t.x,this.y=e.y-t.y,this.z=e.z-t.z,this}multiply(e){return this.x*=e.x,this.y*=e.y,this.z*=e.z,this}multiplyScalar(e){return this.x*=e,this.y*=e,this.z*=e,this}multiplyVectors(e,t){return this.x=e.x*t.x,this.y=e.y*t.y,this.z=e.z*t.z,this}applyEuler(e){return this.applyQuaternion(cc.setFromEuler(e))}applyAxisAngle(e,t){return this.applyQuaternion(cc.setFromAxisAngle(e,t))}applyMatrix3(e){let t=this.x,n=this.y,r=this.z,a=e.elements;return this.x=a[0]*t+a[3]*n+a[6]*r,this.y=a[1]*t+a[4]*n+a[7]*r,this.z=a[2]*t+a[5]*n+a[8]*r,this}applyNormalMatrix(e){return this.applyMatrix3(e).normalize()}applyMatrix4(e){let t=this.x,n=this.y,r=this.z,a=e.elements,s=1/(a[3]*t+a[7]*n+a[11]*r+a[15]);return this.x=(a[0]*t+a[4]*n+a[8]*r+a[12])*s,this.y=(a[1]*t+a[5]*n+a[9]*r+a[13])*s,this.z=(a[2]*t+a[6]*n+a[10]*r+a[14])*s,this}applyQuaternion(e){let t=this.x,n=this.y,r=this.z,a=e.x,s=e.y,o=e.z,l=e.w,c=2*(s*r-o*n),d=2*(o*t-a*r),u=2*(a*n-s*t);return this.x=t+l*c+s*u-o*d,this.y=n+l*d+o*c-a*u,this.z=r+l*u+a*d-s*c,this}project(e){return this.applyMatrix4(e.matrixWorldInverse).applyMatrix4(e.projectionMatrix)}unproject(e){return this.applyMatrix4(e.projectionMatrixInverse).applyMatrix4(e.matrixWorld)}transformDirection(e){let t=this.x,n=this.y,r=this.z,a=e.elements;return this.x=a[0]*t+a[4]*n+a[8]*r,this.y=a[1]*t+a[5]*n+a[9]*r,this.z=a[2]*t+a[6]*n+a[10]*r,this.normalize()}divide(e){return this.x/=e.x,this.y/=e.y,this.z/=e.z,this}divideScalar(e){return this.multiplyScalar(1/e)}min(e){return this.x=Math.min(this.x,e.x),this.y=Math.min(this.y,e.y),this.z=Math.min(this.z,e.z),this}max(e){return this.x=Math.max(this.x,e.x),this.y=Math.max(this.y,e.y),this.z=Math.max(this.z,e.z),this}clamp(e,t){return this.x=Math.max(e.x,Math.min(t.x,this.x)),this.y=Math.max(e.y,Math.min(t.y,this.y)),this.z=Math.max(e.z,Math.min(t.z,this.z)),this}clampScalar(e,t){return this.x=Math.max(e,Math.min(t,this.x)),this.y=Math.max(e,Math.min(t,this.y)),this.z=Math.max(e,Math.min(t,this.z)),this}clampLength(e,t){let n=this.length();return this.divideScalar(n||1).multiplyScalar(Math.max(e,Math.min(t,n)))}floor(){return this.x=Math.floor(this.x),this.y=Math.floor(this.y),this.z=Math.floor(this.z),this}ceil(){return this.x=Math.ceil(this.x),this.y=Math.ceil(this.y),this.z=Math.ceil(this.z),this}round(){return this.x=Math.round(this.x),this.y=Math.round(this.y),this.z=Math.round(this.z),this}roundToZero(){return this.x=Math.trunc(this.x),this.y=Math.trunc(this.y),this.z=Math.trunc(this.z),this}negate(){return this.x=-this.x,this.y=-this.y,this.z=-this.z,this}dot(e){return this.x*e.x+this.y*e.y+this.z*e.z}lengthSq(){return this.x*this.x+this.y*this.y+this.z*this.z}length(){return Math.sqrt(this.x*this.x+this.y*this.y+this.z*this.z)}manhattanLength(){return Math.abs(this.x)+Math.abs(this.y)+Math.abs(this.z)}normalize(){return this.divideScalar(this.length()||1)}setLength(e){return this.normalize().multiplyScalar(e)}lerp(e,t){return this.x+=(e.x-this.x)*t,this.y+=(e.y-this.y)*t,this.z+=(e.z-this.z)*t,this}lerpVectors(e,t,n){return this.x=e.x+(t.x-e.x)*n,this.y=e.y+(t.y-e.y)*n,this.z=e.z+(t.z-e.z)*n,this}cross(e){return this.crossVectors(this,e)}crossVectors(e,t){let n=e.x,r=e.y,a=e.z,s=t.x,o=t.y,l=t.z;return this.x=r*l-a*o,this.y=a*s-n*l,this.z=n*o-r*s,this}projectOnVector(e){let t=e.lengthSq();if(t===0)return this.set(0,0,0);let n=e.dot(this)/t;return this.copy(e).multiplyScalar(n)}projectOnPlane(e){return vs.copy(this).projectOnVector(e),this.sub(vs)}reflect(e){return this.sub(vs.copy(e).multiplyScalar(2*this.dot(e)))}angleTo(e){let t=Math.sqrt(this.lengthSq()*e.lengthSq());if(t===0)return Math.PI/2;let n=this.dot(e)/t;return Math.acos(_t(n,-1,1))}distanceTo(e){return Math.sqrt(this.distanceToSquared(e))}distanceToSquared(e){let t=this.x-e.x,n=this.y-e.y,r=this.z-e.z;return t*t+n*n+r*r}manhattanDistanceTo(e){return Math.abs(this.x-e.x)+Math.abs(this.y-e.y)+Math.abs(this.z-e.z)}setFromSpherical(e){return this.setFromSphericalCoords(e.radius,e.phi,e.theta)}setFromSphericalCoords(e,t,n){let r=Math.sin(t)*e;return this.x=r*Math.sin(n),this.y=Math.cos(t)*e,this.z=r*Math.cos(n),this}setFromCylindrical(e){return this.setFromCylindricalCoords(e.radius,e.theta,e.y)}setFromCylindricalCoords(e,t,n){return this.x=e*Math.sin(t),this.y=n,this.z=e*Math.cos(t),this}setFromMatrixPosition(e){let t=e.elements;return this.x=t[12],this.y=t[13],this.z=t[14],this}setFromMatrixScale(e){let t=this.setFromMatrixColumn(e,0).length(),n=this.setFromMatrixColumn(e,1).length(),r=this.setFromMatrixColumn(e,2).length();return this.x=t,this.y=n,this.z=r,this}setFromMatrixColumn(e,t){return this.fromArray(e.elements,t*4)}setFromMatrix3Column(e,t){return this.fromArray(e.elements,t*3)}setFromEuler(e){return this.x=e._x,this.y=e._y,this.z=e._z,this}setFromColor(e){return this.x=e.r,this.y=e.g,this.z=e.b,this}equals(e){return e.x===this.x&&e.y===this.y&&e.z===this.z}fromArray(e,t=0){return this.x=e[t],this.y=e[t+1],this.z=e[t+2],this}toArray(e=[],t=0){return e[t]=this.x,e[t+1]=this.y,e[t+2]=this.z,e}fromBufferAttribute(e,t){return this.x=e.getX(t),this.y=e.getY(t),this.z=e.getZ(t),this}random(){return this.x=Math.random(),this.y=Math.random(),this.z=Math.random(),this}randomDirection(){let e=(Math.random()-.5)*2,t=Math.random()*Math.PI*2,n=Math.sqrt(1-e**2);return this.x=n*Math.cos(t),this.y=n*Math.sin(t),this.z=e,this}*[Symbol.iterator](){yield this.x,yield this.y,yield this.z}},vs=new D,cc=new Mt,_n=class{constructor(e=new D(1/0,1/0,1/0),t=new D(-1/0,-1/0,-1/0)){this.isBox3=!0,this.min=e,this.max=t}set(e,t){return this.min.copy(e),this.max.copy(t),this}setFromArray(e){this.makeEmpty();for(let t=0,n=e.length;t<n;t+=3)this.expandByPoint(en.fromArray(e,t));return this}setFromBufferAttribute(e){this.makeEmpty();for(let t=0,n=e.count;t<n;t++)this.expandByPoint(en.fromBufferAttribute(e,t));return this}setFromPoints(e){this.makeEmpty();for(let t=0,n=e.length;t<n;t++)this.expandByPoint(e[t]);return this}setFromCenterAndSize(e,t){let n=en.copy(t).multiplyScalar(.5);return this.min.copy(e).sub(n),this.max.copy(e).add(n),this}setFromObject(e,t=!1){return this.makeEmpty(),this.expandByObject(e,t)}clone(){return new this.constructor().copy(this)}copy(e){return this.min.copy(e.min),this.max.copy(e.max),this}makeEmpty(){return this.min.x=this.min.y=this.min.z=1/0,this.max.x=this.max.y=this.max.z=-1/0,this}isEmpty(){return this.max.x<this.min.x||this.max.y<this.min.y||this.max.z<this.min.z}getCenter(e){return this.isEmpty()?e.set(0,0,0):e.addVectors(this.min,this.max).multiplyScalar(.5)}getSize(e){return this.isEmpty()?e.set(0,0,0):e.subVectors(this.max,this.min)}expandByPoint(e){return this.min.min(e),this.max.max(e),this}expandByVector(e){return this.min.sub(e),this.max.add(e),this}expandByScalar(e){return this.min.addScalar(-e),this.max.addScalar(e),this}expandByObject(e,t=!1){e.updateWorldMatrix(!1,!1);let n=e.geometry;if(n!==void 0){let a=n.getAttribute("position");if(t===!0&&a!==void 0&&e.isInstancedMesh!==!0)for(let s=0,o=a.count;s<o;s++)e.isMesh===!0?e.getVertexPosition(s,en):en.fromBufferAttribute(a,s),en.applyMatrix4(e.matrixWorld),this.expandByPoint(en);else e.boundingBox!==void 0?(e.boundingBox===null&&e.computeBoundingBox(),Nr.copy(e.boundingBox)):(n.boundingBox===null&&n.computeBoundingBox(),Nr.copy(n.boundingBox)),Nr.applyMatrix4(e.matrixWorld),this.union(Nr)}let r=e.children;for(let a=0,s=r.length;a<s;a++)this.expandByObject(r[a],t);return this}containsPoint(e){return!(e.x<this.min.x||e.x>this.max.x||e.y<this.min.y||e.y>this.max.y||e.z<this.min.z||e.z>this.max.z)}containsBox(e){return this.min.x<=e.min.x&&e.max.x<=this.max.x&&this.min.y<=e.min.y&&e.max.y<=this.max.y&&this.min.z<=e.min.z&&e.max.z<=this.max.z}getParameter(e,t){return t.set((e.x-this.min.x)/(this.max.x-this.min.x),(e.y-this.min.y)/(this.max.y-this.min.y),(e.z-this.min.z)/(this.max.z-this.min.z))}intersectsBox(e){return!(e.max.x<this.min.x||e.min.x>this.max.x||e.max.y<this.min.y||e.min.y>this.max.y||e.max.z<this.min.z||e.min.z>this.max.z)}intersectsSphere(e){return this.clampPoint(e.center,en),en.distanceToSquared(e.center)<=e.radius*e.radius}intersectsPlane(e){let t,n;return e.normal.x>0?(t=e.normal.x*this.min.x,n=e.normal.x*this.max.x):(t=e.normal.x*this.max.x,n=e.normal.x*this.min.x),e.normal.y>0?(t+=e.normal.y*this.min.y,n+=e.normal.y*this.max.y):(t+=e.normal.y*this.max.y,n+=e.normal.y*this.min.y),e.normal.z>0?(t+=e.normal.z*this.min.z,n+=e.normal.z*this.max.z):(t+=e.normal.z*this.max.z,n+=e.normal.z*this.min.z),t<=-e.constant&&n>=-e.constant}intersectsTriangle(e){if(this.isEmpty())return!1;this.getCenter(tr),kr.subVectors(this.max,tr),bi.subVectors(e.a,tr),Si.subVectors(e.b,tr),Ci.subVectors(e.c,tr),Rn.subVectors(Si,bi),Bn.subVectors(Ci,Si),Yn.subVectors(bi,Ci);let t=[0,-Rn.z,Rn.y,0,-Bn.z,Bn.y,0,-Yn.z,Yn.y,Rn.z,0,-Rn.x,Bn.z,0,-Bn.x,Yn.z,0,-Yn.x,-Rn.y,Rn.x,0,-Bn.y,Bn.x,0,-Yn.y,Yn.x,0];return!_s(t,bi,Si,Ci,kr)||(t=[1,0,0,0,1,0,0,0,1],!_s(t,bi,Si,Ci,kr))?!1:(Ur.crossVectors(Rn,Bn),t=[Ur.x,Ur.y,Ur.z],_s(t,bi,Si,Ci,kr))}clampPoint(e,t){return t.copy(e).clamp(this.min,this.max)}distanceToPoint(e){return this.clampPoint(e,en).distanceTo(e)}getBoundingSphere(e){return this.isEmpty()?e.makeEmpty():(this.getCenter(e.center),e.radius=this.getSize(en).length()*.5),e}intersect(e){return this.min.max(e.min),this.max.min(e.max),this.isEmpty()&&this.makeEmpty(),this}union(e){return this.min.min(e.min),this.max.max(e.max),this}applyMatrix4(e){return this.isEmpty()?this:(gn[0].set(this.min.x,this.min.y,this.min.z).applyMatrix4(e),gn[1].set(this.min.x,this.min.y,this.max.z).applyMatrix4(e),gn[2].set(this.min.x,this.max.y,this.min.z).applyMatrix4(e),gn[3].set(this.min.x,this.max.y,this.max.z).applyMatrix4(e),gn[4].set(this.max.x,this.min.y,this.min.z).applyMatrix4(e),gn[5].set(this.max.x,this.min.y,this.max.z).applyMatrix4(e),gn[6].set(this.max.x,this.max.y,this.min.z).applyMatrix4(e),gn[7].set(this.max.x,this.max.y,this.max.z).applyMatrix4(e),this.setFromPoints(gn),this)}translate(e){return this.min.add(e),this.max.add(e),this}equals(e){return e.min.equals(this.min)&&e.max.equals(this.max)}},gn=[new D,new D,new D,new D,new D,new D,new D,new D],en=new D,Nr=new _n,bi=new D,Si=new D,Ci=new D,Rn=new D,Bn=new D,Yn=new D,tr=new D,kr=new D,Ur=new D,jn=new D;function _s(i,e,t,n,r){for(let a=0,s=i.length-3;a<=s;a+=3){jn.fromArray(i,a);let o=r.x*Math.abs(jn.x)+r.y*Math.abs(jn.y)+r.z*Math.abs(jn.z),l=e.dot(jn),c=t.dot(jn),d=n.dot(jn);if(Math.max(-Math.max(l,c,d),Math.min(l,c,d))>o)return!1}return!0}var Pp=new _n,nr=new D,Ms=new D,Mn=class{constructor(e=new D,t=-1){this.isSphere=!0,this.center=e,this.radius=t}set(e,t){return this.center.copy(e),this.radius=t,this}setFromPoints(e,t){let n=this.center;t!==void 0?n.copy(t):Pp.setFromPoints(e).getCenter(n);let r=0;for(let a=0,s=e.length;a<s;a++)r=Math.max(r,n.distanceToSquared(e[a]));return this.radius=Math.sqrt(r),this}copy(e){return this.center.copy(e.center),this.radius=e.radius,this}isEmpty(){return this.radius<0}makeEmpty(){return this.center.set(0,0,0),this.radius=-1,this}containsPoint(e){return e.distanceToSquared(this.center)<=this.radius*this.radius}distanceToPoint(e){return e.distanceTo(this.center)-this.radius}intersectsSphere(e){let t=this.radius+e.radius;return e.center.distanceToSquared(this.center)<=t*t}intersectsBox(e){return e.intersectsSphere(this)}intersectsPlane(e){return Math.abs(e.distanceToPoint(this.center))<=this.radius}clampPoint(e,t){let n=this.center.distanceToSquared(e);return t.copy(e),n>this.radius*this.radius&&(t.sub(this.center).normalize(),t.multiplyScalar(this.radius).add(this.center)),t}getBoundingBox(e){return this.isEmpty()?(e.makeEmpty(),e):(e.set(this.center,this.center),e.expandByScalar(this.radius),e)}applyMatrix4(e){return this.center.applyMatrix4(e),this.radius=this.radius*e.getMaxScaleOnAxis(),this}translate(e){return this.center.add(e),this}expandByPoint(e){if(this.isEmpty())return this.center.copy(e),this.radius=0,this;nr.subVectors(e,this.center);let t=nr.lengthSq();if(t>this.radius*this.radius){let n=Math.sqrt(t),r=(n-this.radius)*.5;this.center.addScaledVector(nr,r/n),this.radius+=r}return this}union(e){return e.isEmpty()?this:this.isEmpty()?(this.copy(e),this):(this.center.equals(e.center)===!0?this.radius=Math.max(this.radius,e.radius):(Ms.subVectors(e.center,this.center).setLength(e.radius),this.expandByPoint(nr.copy(e.center).add(Ms)),this.expandByPoint(nr.copy(e.center).sub(Ms))),this)}equals(e){return e.center.equals(this.center)&&e.radius===this.radius}clone(){return new this.constructor().copy(this)}},yn=new D,ws=new D,Or=new D,Ln=new D,As=new D,Hr=new D,Ts=new D,ai=class{constructor(e=new D,t=new D(0,0,-1)){this.origin=e,this.direction=t}set(e,t){return this.origin.copy(e),this.direction.copy(t),this}copy(e){return this.origin.copy(e.origin),this.direction.copy(e.direction),this}at(e,t){return t.copy(this.origin).addScaledVector(this.direction,e)}lookAt(e){return this.direction.copy(e).sub(this.origin).normalize(),this}recast(e){return this.origin.copy(this.at(e,yn)),this}closestPointToPoint(e,t){t.subVectors(e,this.origin);let n=t.dot(this.direction);return n<0?t.copy(this.origin):t.copy(this.origin).addScaledVector(this.direction,n)}distanceToPoint(e){return Math.sqrt(this.distanceSqToPoint(e))}distanceSqToPoint(e){let t=yn.subVectors(e,this.origin).dot(this.direction);return t<0?this.origin.distanceToSquared(e):(yn.copy(this.origin).addScaledVector(this.direction,t),yn.distanceToSquared(e))}distanceSqToSegment(e,t,n,r){ws.copy(e).add(t).multiplyScalar(.5),Or.copy(t).sub(e).normalize(),Ln.copy(this.origin).sub(ws);let a=e.distanceTo(t)*.5,s=-this.direction.dot(Or),o=Ln.dot(this.direction),l=-Ln.dot(Or),c=Ln.lengthSq(),d=Math.abs(1-s*s),u,h,p,x;if(d>0)if(u=s*l-o,h=s*o-l,x=a*d,u>=0)if(h>=-x)if(h<=x){let y=1/d;u*=y,h*=y,p=u*(u+s*h+2*o)+h*(s*u+h+2*l)+c}else h=a,u=Math.max(0,-(s*h+o)),p=-u*u+h*(h+2*l)+c;else h=-a,u=Math.max(0,-(s*h+o)),p=-u*u+h*(h+2*l)+c;else h<=-x?(u=Math.max(0,-(-s*a+o)),h=u>0?-a:Math.min(Math.max(-a,-l),a),p=-u*u+h*(h+2*l)+c):h<=x?(u=0,h=Math.min(Math.max(-a,-l),a),p=h*(h+2*l)+c):(u=Math.max(0,-(s*a+o)),h=u>0?a:Math.min(Math.max(-a,-l),a),p=-u*u+h*(h+2*l)+c);else h=s>0?-a:a,u=Math.max(0,-(s*h+o)),p=-u*u+h*(h+2*l)+c;return n&&n.copy(this.origin).addScaledVector(this.direction,u),r&&r.copy(ws).addScaledVector(Or,h),p}intersectSphere(e,t){yn.subVectors(e.center,this.origin);let n=yn.dot(this.direction),r=yn.dot(yn)-n*n,a=e.radius*e.radius;if(r>a)return null;let s=Math.sqrt(a-r),o=n-s,l=n+s;return l<0?null:o<0?this.at(l,t):this.at(o,t)}intersectsSphere(e){return this.distanceSqToPoint(e.center)<=e.radius*e.radius}distanceToPlane(e){let t=e.normal.dot(this.direction);if(t===0)return e.distanceToPoint(this.origin)===0?0:null;let n=-(this.origin.dot(e.normal)+e.constant)/t;return n>=0?n:null}intersectPlane(e,t){let n=this.distanceToPlane(e);return n===null?null:this.at(n,t)}intersectsPlane(e){let t=e.distanceToPoint(this.origin);return t===0||e.normal.dot(this.direction)*t<0}intersectBox(e,t){let n,r,a,s,o,l,c=1/this.direction.x,d=1/this.direction.y,u=1/this.direction.z,h=this.origin;return c>=0?(n=(e.min.x-h.x)*c,r=(e.max.x-h.x)*c):(n=(e.max.x-h.x)*c,r=(e.min.x-h.x)*c),d>=0?(a=(e.min.y-h.y)*d,s=(e.max.y-h.y)*d):(a=(e.max.y-h.y)*d,s=(e.min.y-h.y)*d),n>s||a>r||((a>n||isNaN(n))&&(n=a),(s<r||isNaN(r))&&(r=s),u>=0?(o=(e.min.z-h.z)*u,l=(e.max.z-h.z)*u):(o=(e.max.z-h.z)*u,l=(e.min.z-h.z)*u),n>l||o>r)||((o>n||n!==n)&&(n=o),(l<r||r!==r)&&(r=l),r<0)?null:this.at(n>=0?n:r,t)}intersectsBox(e){return this.intersectBox(e,yn)!==null}intersectTriangle(e,t,n,r,a){As.subVectors(t,e),Hr.subVectors(n,e),Ts.crossVectors(As,Hr);let s=this.direction.dot(Ts),o;if(s>0){if(r)return null;o=1}else if(s<0)o=-1,s=-s;else return null;Ln.subVectors(this.origin,e);let l=o*this.direction.dot(Hr.crossVectors(Ln,Hr));if(l<0)return null;let c=o*this.direction.dot(As.cross(Ln));if(c<0||l+c>s)return null;let d=-o*Ln.dot(Ts);return d<0?null:this.at(d/s,a)}applyMatrix4(e){return this.origin.applyMatrix4(e),this.direction.transformDirection(e),this}equals(e){return e.origin.equals(this.origin)&&e.direction.equals(this.direction)}clone(){return new this.constructor().copy(this)}},Ke=class i{constructor(e,t,n,r,a,s,o,l,c,d,u,h,p,x,y,f){i.prototype.isMatrix4=!0,this.elements=[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1],e!==void 0&&this.set(e,t,n,r,a,s,o,l,c,d,u,h,p,x,y,f)}set(e,t,n,r,a,s,o,l,c,d,u,h,p,x,y,f){let m=this.elements;return m[0]=e,m[4]=t,m[8]=n,m[12]=r,m[1]=a,m[5]=s,m[9]=o,m[13]=l,m[2]=c,m[6]=d,m[10]=u,m[14]=h,m[3]=p,m[7]=x,m[11]=y,m[15]=f,this}identity(){return this.set(1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1),this}clone(){return new i().fromArray(this.elements)}copy(e){let t=this.elements,n=e.elements;return t[0]=n[0],t[1]=n[1],t[2]=n[2],t[3]=n[3],t[4]=n[4],t[5]=n[5],t[6]=n[6],t[7]=n[7],t[8]=n[8],t[9]=n[9],t[10]=n[10],t[11]=n[11],t[12]=n[12],t[13]=n[13],t[14]=n[14],t[15]=n[15],this}copyPosition(e){let t=this.elements,n=e.elements;return t[12]=n[12],t[13]=n[13],t[14]=n[14],this}setFromMatrix3(e){let t=e.elements;return this.set(t[0],t[3],t[6],0,t[1],t[4],t[7],0,t[2],t[5],t[8],0,0,0,0,1),this}extractBasis(e,t,n){return e.setFromMatrixColumn(this,0),t.setFromMatrixColumn(this,1),n.setFromMatrixColumn(this,2),this}makeBasis(e,t,n){return this.set(e.x,t.x,n.x,0,e.y,t.y,n.y,0,e.z,t.z,n.z,0,0,0,0,1),this}extractRotation(e){let t=this.elements,n=e.elements,r=1/Ei.setFromMatrixColumn(e,0).length(),a=1/Ei.setFromMatrixColumn(e,1).length(),s=1/Ei.setFromMatrixColumn(e,2).length();return t[0]=n[0]*r,t[1]=n[1]*r,t[2]=n[2]*r,t[3]=0,t[4]=n[4]*a,t[5]=n[5]*a,t[6]=n[6]*a,t[7]=0,t[8]=n[8]*s,t[9]=n[9]*s,t[10]=n[10]*s,t[11]=0,t[12]=0,t[13]=0,t[14]=0,t[15]=1,this}makeRotationFromEuler(e){let t=this.elements,n=e.x,r=e.y,a=e.z,s=Math.cos(n),o=Math.sin(n),l=Math.cos(r),c=Math.sin(r),d=Math.cos(a),u=Math.sin(a);if(e.order==="XYZ"){let h=s*d,p=s*u,x=o*d,y=o*u;t[0]=l*d,t[4]=-l*u,t[8]=c,t[1]=p+x*c,t[5]=h-y*c,t[9]=-o*l,t[2]=y-h*c,t[6]=x+p*c,t[10]=s*l}else if(e.order==="YXZ"){let h=l*d,p=l*u,x=c*d,y=c*u;t[0]=h+y*o,t[4]=x*o-p,t[8]=s*c,t[1]=s*u,t[5]=s*d,t[9]=-o,t[2]=p*o-x,t[6]=y+h*o,t[10]=s*l}else if(e.order==="ZXY"){let h=l*d,p=l*u,x=c*d,y=c*u;t[0]=h-y*o,t[4]=-s*u,t[8]=x+p*o,t[1]=p+x*o,t[5]=s*d,t[9]=y-h*o,t[2]=-s*c,t[6]=o,t[10]=s*l}else if(e.order==="ZYX"){let h=s*d,p=s*u,x=o*d,y=o*u;t[0]=l*d,t[4]=x*c-p,t[8]=h*c+y,t[1]=l*u,t[5]=y*c+h,t[9]=p*c-x,t[2]=-c,t[6]=o*l,t[10]=s*l}else if(e.order==="YZX"){let h=s*l,p=s*c,x=o*l,y=o*c;t[0]=l*d,t[4]=y-h*u,t[8]=x*u+p,t[1]=u,t[5]=s*d,t[9]=-o*d,t[2]=-c*d,t[6]=p*u+x,t[10]=h-y*u}else if(e.order==="XZY"){let h=s*l,p=s*c,x=o*l,y=o*c;t[0]=l*d,t[4]=-u,t[8]=c*d,t[1]=h*u+y,t[5]=s*d,t[9]=p*u-x,t[2]=x*u-p,t[6]=o*d,t[10]=y*u+h}return t[3]=0,t[7]=0,t[11]=0,t[12]=0,t[13]=0,t[14]=0,t[15]=1,this}makeRotationFromQuaternion(e){return this.compose(Fp,e,Np)}lookAt(e,t,n){let r=this.elements;return Wt.subVectors(e,t),Wt.lengthSq()===0&&(Wt.z=1),Wt.normalize(),Dn.crossVectors(n,Wt),Dn.lengthSq()===0&&(Math.abs(n.z)===1?Wt.x+=1e-4:Wt.z+=1e-4,Wt.normalize(),Dn.crossVectors(n,Wt)),Dn.normalize(),Gr.crossVectors(Wt,Dn),r[0]=Dn.x,r[4]=Gr.x,r[8]=Wt.x,r[1]=Dn.y,r[5]=Gr.y,r[9]=Wt.y,r[2]=Dn.z,r[6]=Gr.z,r[10]=Wt.z,this}multiply(e){return this.multiplyMatrices(this,e)}premultiply(e){return this.multiplyMatrices(e,this)}multiplyMatrices(e,t){let n=e.elements,r=t.elements,a=this.elements,s=n[0],o=n[4],l=n[8],c=n[12],d=n[1],u=n[5],h=n[9],p=n[13],x=n[2],y=n[6],f=n[10],m=n[14],C=n[3],g=n[7],_=n[11],R=n[15],A=r[0],w=r[4],I=r[8],S=r[12],v=r[1],P=r[5],G=r[9],$=r[13],L=r[2],N=r[6],V=r[10],Y=r[14],X=r[3],q=r[7],Q=r[11],ne=r[15];return a[0]=s*A+o*v+l*L+c*X,a[4]=s*w+o*P+l*N+c*q,a[8]=s*I+o*G+l*V+c*Q,a[12]=s*S+o*$+l*Y+c*ne,a[1]=d*A+u*v+h*L+p*X,a[5]=d*w+u*P+h*N+p*q,a[9]=d*I+u*G+h*V+p*Q,a[13]=d*S+u*$+h*Y+p*ne,a[2]=x*A+y*v+f*L+m*X,a[6]=x*w+y*P+f*N+m*q,a[10]=x*I+y*G+f*V+m*Q,a[14]=x*S+y*$+f*Y+m*ne,a[3]=C*A+g*v+_*L+R*X,a[7]=C*w+g*P+_*N+R*q,a[11]=C*I+g*G+_*V+R*Q,a[15]=C*S+g*$+_*Y+R*ne,this}multiplyScalar(e){let t=this.elements;return t[0]*=e,t[4]*=e,t[8]*=e,t[12]*=e,t[1]*=e,t[5]*=e,t[9]*=e,t[13]*=e,t[2]*=e,t[6]*=e,t[10]*=e,t[14]*=e,t[3]*=e,t[7]*=e,t[11]*=e,t[15]*=e,this}determinant(){let e=this.elements,t=e[0],n=e[4],r=e[8],a=e[12],s=e[1],o=e[5],l=e[9],c=e[13],d=e[2],u=e[6],h=e[10],p=e[14],x=e[3],y=e[7],f=e[11],m=e[15];return x*(+a*l*u-r*c*u-a*o*h+n*c*h+r*o*p-n*l*p)+y*(+t*l*p-t*c*h+a*s*h-r*s*p+r*c*d-a*l*d)+f*(+t*c*u-t*o*p-a*s*u+n*s*p+a*o*d-n*c*d)+m*(-r*o*d-t*l*u+t*o*h+r*s*u-n*s*h+n*l*d)}transpose(){let e=this.elements,t;return t=e[1],e[1]=e[4],e[4]=t,t=e[2],e[2]=e[8],e[8]=t,t=e[6],e[6]=e[9],e[9]=t,t=e[3],e[3]=e[12],e[12]=t,t=e[7],e[7]=e[13],e[13]=t,t=e[11],e[11]=e[14],e[14]=t,this}setPosition(e,t,n){let r=this.elements;return e.isVector3?(r[12]=e.x,r[13]=e.y,r[14]=e.z):(r[12]=e,r[13]=t,r[14]=n),this}invert(){let e=this.elements,t=e[0],n=e[1],r=e[2],a=e[3],s=e[4],o=e[5],l=e[6],c=e[7],d=e[8],u=e[9],h=e[10],p=e[11],x=e[12],y=e[13],f=e[14],m=e[15],C=u*f*c-y*h*c+y*l*p-o*f*p-u*l*m+o*h*m,g=x*h*c-d*f*c-x*l*p+s*f*p+d*l*m-s*h*m,_=d*y*c-x*u*c+x*o*p-s*y*p-d*o*m+s*u*m,R=x*u*l-d*y*l-x*o*h+s*y*h+d*o*f-s*u*f,A=t*C+n*g+r*_+a*R;if(A===0)return this.set(0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0);let w=1/A;return e[0]=C*w,e[1]=(y*h*a-u*f*a-y*r*p+n*f*p+u*r*m-n*h*m)*w,e[2]=(o*f*a-y*l*a+y*r*c-n*f*c-o*r*m+n*l*m)*w,e[3]=(u*l*a-o*h*a-u*r*c+n*h*c+o*r*p-n*l*p)*w,e[4]=g*w,e[5]=(d*f*a-x*h*a+x*r*p-t*f*p-d*r*m+t*h*m)*w,e[6]=(x*l*a-s*f*a-x*r*c+t*f*c+s*r*m-t*l*m)*w,e[7]=(s*h*a-d*l*a+d*r*c-t*h*c-s*r*p+t*l*p)*w,e[8]=_*w,e[9]=(x*u*a-d*y*a-x*n*p+t*y*p+d*n*m-t*u*m)*w,e[10]=(s*y*a-x*o*a+x*n*c-t*y*c-s*n*m+t*o*m)*w,e[11]=(d*o*a-s*u*a-d*n*c+t*u*c+s*n*p-t*o*p)*w,e[12]=R*w,e[13]=(d*y*r-x*u*r+x*n*h-t*y*h-d*n*f+t*u*f)*w,e[14]=(x*o*r-s*y*r-x*n*l+t*y*l+s*n*f-t*o*f)*w,e[15]=(s*u*r-d*o*r+d*n*l-t*u*l-s*n*h+t*o*h)*w,this}scale(e){let t=this.elements,n=e.x,r=e.y,a=e.z;return t[0]*=n,t[4]*=r,t[8]*=a,t[1]*=n,t[5]*=r,t[9]*=a,t[2]*=n,t[6]*=r,t[10]*=a,t[3]*=n,t[7]*=r,t[11]*=a,this}getMaxScaleOnAxis(){let e=this.elements,t=e[0]*e[0]+e[1]*e[1]+e[2]*e[2],n=e[4]*e[4]+e[5]*e[5]+e[6]*e[6],r=e[8]*e[8]+e[9]*e[9]+e[10]*e[10];return Math.sqrt(Math.max(t,n,r))}makeTranslation(e,t,n){return e.isVector3?this.set(1,0,0,e.x,0,1,0,e.y,0,0,1,e.z,0,0,0,1):this.set(1,0,0,e,0,1,0,t,0,0,1,n,0,0,0,1),this}makeRotationX(e){let t=Math.cos(e),n=Math.sin(e);return this.set(1,0,0,0,0,t,-n,0,0,n,t,0,0,0,0,1),this}makeRotationY(e){let t=Math.cos(e),n=Math.sin(e);return this.set(t,0,n,0,0,1,0,0,-n,0,t,0,0,0,0,1),this}makeRotationZ(e){let t=Math.cos(e),n=Math.sin(e);return this.set(t,-n,0,0,n,t,0,0,0,0,1,0,0,0,0,1),this}makeRotationAxis(e,t){let n=Math.cos(t),r=Math.sin(t),a=1-n,s=e.x,o=e.y,l=e.z,c=a*s,d=a*o;return this.set(c*s+n,c*o-r*l,c*l+r*o,0,c*o+r*l,d*o+n,d*l-r*s,0,c*l-r*o,d*l+r*s,a*l*l+n,0,0,0,0,1),this}makeScale(e,t,n){return this.set(e,0,0,0,0,t,0,0,0,0,n,0,0,0,0,1),this}makeShear(e,t,n,r,a,s){return this.set(1,n,a,0,e,1,s,0,t,r,1,0,0,0,0,1),this}compose(e,t,n){let r=this.elements,a=t._x,s=t._y,o=t._z,l=t._w,c=a+a,d=s+s,u=o+o,h=a*c,p=a*d,x=a*u,y=s*d,f=s*u,m=o*u,C=l*c,g=l*d,_=l*u,R=n.x,A=n.y,w=n.z;return r[0]=(1-(y+m))*R,r[1]=(p+_)*R,r[2]=(x-g)*R,r[3]=0,r[4]=(p-_)*A,r[5]=(1-(h+m))*A,r[6]=(f+C)*A,r[7]=0,r[8]=(x+g)*w,r[9]=(f-C)*w,r[10]=(1-(h+y))*w,r[11]=0,r[12]=e.x,r[13]=e.y,r[14]=e.z,r[15]=1,this}decompose(e,t,n){let r=this.elements,a=Ei.set(r[0],r[1],r[2]).length(),s=Ei.set(r[4],r[5],r[6]).length(),o=Ei.set(r[8],r[9],r[10]).length();this.determinant()<0&&(a=-a),e.x=r[12],e.y=r[13],e.z=r[14],tn.copy(this);let c=1/a,d=1/s,u=1/o;return tn.elements[0]*=c,tn.elements[1]*=c,tn.elements[2]*=c,tn.elements[4]*=d,tn.elements[5]*=d,tn.elements[6]*=d,tn.elements[8]*=u,tn.elements[9]*=u,tn.elements[10]*=u,t.setFromRotationMatrix(tn),n.x=a,n.y=s,n.z=o,this}makePerspective(e,t,n,r,a,s,o=vn){let l=this.elements,c=2*a/(t-e),d=2*a/(n-r),u=(t+e)/(t-e),h=(n+r)/(n-r),p,x;if(o===vn)p=-(s+a)/(s-a),x=-2*s*a/(s-a);else if(o===pa)p=-s/(s-a),x=-s*a/(s-a);else throw new Error("THREE.Matrix4.makePerspective(): Invalid coordinate system: "+o);return l[0]=c,l[4]=0,l[8]=u,l[12]=0,l[1]=0,l[5]=d,l[9]=h,l[13]=0,l[2]=0,l[6]=0,l[10]=p,l[14]=x,l[3]=0,l[7]=0,l[11]=-1,l[15]=0,this}makeOrthographic(e,t,n,r,a,s,o=vn){let l=this.elements,c=1/(t-e),d=1/(n-r),u=1/(s-a),h=(t+e)*c,p=(n+r)*d,x,y;if(o===vn)x=(s+a)*u,y=-2*u;else if(o===pa)x=a*u,y=-1*u;else throw new Error("THREE.Matrix4.makeOrthographic(): Invalid coordinate system: "+o);return l[0]=2*c,l[4]=0,l[8]=0,l[12]=-h,l[1]=0,l[5]=2*d,l[9]=0,l[13]=-p,l[2]=0,l[6]=0,l[10]=y,l[14]=-x,l[3]=0,l[7]=0,l[11]=0,l[15]=1,this}equals(e){let t=this.elements,n=e.elements;for(let r=0;r<16;r++)if(t[r]!==n[r])return!1;return!0}fromArray(e,t=0){for(let n=0;n<16;n++)this.elements[n]=e[n+t];return this}toArray(e=[],t=0){let n=this.elements;return e[t]=n[0],e[t+1]=n[1],e[t+2]=n[2],e[t+3]=n[3],e[t+4]=n[4],e[t+5]=n[5],e[t+6]=n[6],e[t+7]=n[7],e[t+8]=n[8],e[t+9]=n[9],e[t+10]=n[10],e[t+11]=n[11],e[t+12]=n[12],e[t+13]=n[13],e[t+14]=n[14],e[t+15]=n[15],e}},Ei=new D,tn=new Ke,Fp=new D(0,0,0),Np=new D(1,1,1),Dn=new D,Gr=new D,Wt=new D,dc=new Ke,uc=new Mt,On=class i{constructor(e=0,t=0,n=0,r=i.DEFAULT_ORDER){this.isEuler=!0,this._x=e,this._y=t,this._z=n,this._order=r}get x(){return this._x}set x(e){this._x=e,this._onChangeCallback()}get y(){return this._y}set y(e){this._y=e,this._onChangeCallback()}get z(){return this._z}set z(e){this._z=e,this._onChangeCallback()}get order(){return this._order}set order(e){this._order=e,this._onChangeCallback()}set(e,t,n,r=this._order){return this._x=e,this._y=t,this._z=n,this._order=r,this._onChangeCallback(),this}clone(){return new this.constructor(this._x,this._y,this._z,this._order)}copy(e){return this._x=e._x,this._y=e._y,this._z=e._z,this._order=e._order,this._onChangeCallback(),this}setFromRotationMatrix(e,t=this._order,n=!0){let r=e.elements,a=r[0],s=r[4],o=r[8],l=r[1],c=r[5],d=r[9],u=r[2],h=r[6],p=r[10];switch(t){case"XYZ":this._y=Math.asin(_t(o,-1,1)),Math.abs(o)<.9999999?(this._x=Math.atan2(-d,p),this._z=Math.atan2(-s,a)):(this._x=Math.atan2(h,c),this._z=0);break;case"YXZ":this._x=Math.asin(-_t(d,-1,1)),Math.abs(d)<.9999999?(this._y=Math.atan2(o,p),this._z=Math.atan2(l,c)):(this._y=Math.atan2(-u,a),this._z=0);break;case"ZXY":this._x=Math.asin(_t(h,-1,1)),Math.abs(h)<.9999999?(this._y=Math.atan2(-u,p),this._z=Math.atan2(-s,c)):(this._y=0,this._z=Math.atan2(l,a));break;case"ZYX":this._y=Math.asin(-_t(u,-1,1)),Math.abs(u)<.9999999?(this._x=Math.atan2(h,p),this._z=Math.atan2(l,a)):(this._x=0,this._z=Math.atan2(-s,c));break;case"YZX":this._z=Math.asin(_t(l,-1,1)),Math.abs(l)<.9999999?(this._x=Math.atan2(-d,c),this._y=Math.atan2(-u,a)):(this._x=0,this._y=Math.atan2(o,p));break;case"XZY":this._z=Math.asin(-_t(s,-1,1)),Math.abs(s)<.9999999?(this._x=Math.atan2(h,c),this._y=Math.atan2(o,a)):(this._x=Math.atan2(-d,p),this._y=0);break;default:console.warn("THREE.Euler: .setFromRotationMatrix() encountered an unknown order: "+t)}return this._order=t,n===!0&&this._onChangeCallback(),this}setFromQuaternion(e,t,n){return dc.makeRotationFromQuaternion(e),this.setFromRotationMatrix(dc,t,n)}setFromVector3(e,t=this._order){return this.set(e.x,e.y,e.z,t)}reorder(e){return uc.setFromEuler(this),this.setFromQuaternion(uc,e)}equals(e){return e._x===this._x&&e._y===this._y&&e._z===this._z&&e._order===this._order}fromArray(e){return this._x=e[0],this._y=e[1],this._z=e[2],e[3]!==void 0&&(this._order=e[3]),this._onChangeCallback(),this}toArray(e=[],t=0){return e[t]=this._x,e[t+1]=this._y,e[t+2]=this._z,e[t+3]=this._order,e}_onChange(e){return this._onChangeCallback=e,this}_onChangeCallback(){}*[Symbol.iterator](){yield this._x,yield this._y,yield this._z,yield this._order}};On.DEFAULT_ORDER="XYZ";var pr=class{constructor(){this.mask=1}set(e){this.mask=(1<<e|0)>>>0}enable(e){this.mask|=1<<e|0}enableAll(){this.mask=-1}toggle(e){this.mask^=1<<e|0}disable(e){this.mask&=~(1<<e|0)}disableAll(){this.mask=0}test(e){return(this.mask&e.mask)!==0}isEnabled(e){return(this.mask&(1<<e|0))!==0}},kp=0,hc=new D,vi=new Mt,bn=new Ke,zr=new D,ir=new D,Up=new D,Op=new Mt,pc=new D(1,0,0),mc=new D(0,1,0),fc=new D(0,0,1),Hp={type:"added"},Gp={type:"removed"},Ft=class i extends hn{constructor(){super(),this.isObject3D=!0,Object.defineProperty(this,"id",{value:kp++}),this.uuid=Yi(),this.name="",this.type="Object3D",this.parent=null,this.children=[],this.up=i.DEFAULT_UP.clone();let e=new D,t=new On,n=new Mt,r=new D(1,1,1);function a(){n.setFromEuler(t,!1)}function s(){t.setFromQuaternion(n,void 0,!1)}t._onChange(a),n._onChange(s),Object.defineProperties(this,{position:{configurable:!0,enumerable:!0,value:e},rotation:{configurable:!0,enumerable:!0,value:t},quaternion:{configurable:!0,enumerable:!0,value:n},scale:{configurable:!0,enumerable:!0,value:r},modelViewMatrix:{value:new Ke},normalMatrix:{value:new Ue}}),this.matrix=new Ke,this.matrixWorld=new Ke,this.matrixAutoUpdate=i.DEFAULT_MATRIX_AUTO_UPDATE,this.matrixWorldAutoUpdate=i.DEFAULT_MATRIX_WORLD_AUTO_UPDATE,this.matrixWorldNeedsUpdate=!1,this.layers=new pr,this.visible=!0,this.castShadow=!1,this.receiveShadow=!1,this.frustumCulled=!0,this.renderOrder=0,this.animations=[],this.userData={}}onBeforeShadow(){}onAfterShadow(){}onBeforeRender(){}onAfterRender(){}applyMatrix4(e){this.matrixAutoUpdate&&this.updateMatrix(),this.matrix.premultiply(e),this.matrix.decompose(this.position,this.quaternion,this.scale)}applyQuaternion(e){return this.quaternion.premultiply(e),this}setRotationFromAxisAngle(e,t){this.quaternion.setFromAxisAngle(e,t)}setRotationFromEuler(e){this.quaternion.setFromEuler(e,!0)}setRotationFromMatrix(e){this.quaternion.setFromRotationMatrix(e)}setRotationFromQuaternion(e){this.quaternion.copy(e)}rotateOnAxis(e,t){return vi.setFromAxisAngle(e,t),this.quaternion.multiply(vi),this}rotateOnWorldAxis(e,t){return vi.setFromAxisAngle(e,t),this.quaternion.premultiply(vi),this}rotateX(e){return this.rotateOnAxis(pc,e)}rotateY(e){return this.rotateOnAxis(mc,e)}rotateZ(e){return this.rotateOnAxis(fc,e)}translateOnAxis(e,t){return hc.copy(e).applyQuaternion(this.quaternion),this.position.add(hc.multiplyScalar(t)),this}translateX(e){return this.translateOnAxis(pc,e)}translateY(e){return this.translateOnAxis(mc,e)}translateZ(e){return this.translateOnAxis(fc,e)}localToWorld(e){return this.updateWorldMatrix(!0,!1),e.applyMatrix4(this.matrixWorld)}worldToLocal(e){return this.updateWorldMatrix(!0,!1),e.applyMatrix4(bn.copy(this.matrixWorld).invert())}lookAt(e,t,n){e.isVector3?zr.copy(e):zr.set(e,t,n);let r=this.parent;this.updateWorldMatrix(!0,!1),ir.setFromMatrixPosition(this.matrixWorld),this.isCamera||this.isLight?bn.lookAt(ir,zr,this.up):bn.lookAt(zr,ir,this.up),this.quaternion.setFromRotationMatrix(bn),r&&(bn.extractRotation(r.matrixWorld),vi.setFromRotationMatrix(bn),this.quaternion.premultiply(vi.invert()))}add(e){if(arguments.length>1){for(let t=0;t<arguments.length;t++)this.add(arguments[t]);return this}return e===this?(console.error("THREE.Object3D.add: object can't be added as a child of itself.",e),this):(e&&e.isObject3D?(e.parent!==null&&e.parent.remove(e),e.parent=this,this.children.push(e),e.dispatchEvent(Hp)):console.error("THREE.Object3D.add: object not an instance of THREE.Object3D.",e),this)}remove(e){if(arguments.length>1){for(let n=0;n<arguments.length;n++)this.remove(arguments[n]);return this}let t=this.children.indexOf(e);return t!==-1&&(e.parent=null,this.children.splice(t,1),e.dispatchEvent(Gp)),this}removeFromParent(){let e=this.parent;return e!==null&&e.remove(this),this}clear(){return this.remove(...this.children)}attach(e){return this.updateWorldMatrix(!0,!1),bn.copy(this.matrixWorld).invert(),e.parent!==null&&(e.parent.updateWorldMatrix(!0,!1),bn.multiply(e.parent.matrixWorld)),e.applyMatrix4(bn),this.add(e),e.updateWorldMatrix(!1,!0),this}getObjectById(e){return this.getObjectByProperty("id",e)}getObjectByName(e){return this.getObjectByProperty("name",e)}getObjectByProperty(e,t){if(this[e]===t)return this;for(let n=0,r=this.children.length;n<r;n++){let s=this.children[n].getObjectByProperty(e,t);if(s!==void 0)return s}}getObjectsByProperty(e,t,n=[]){this[e]===t&&n.push(this);let r=this.children;for(let a=0,s=r.length;a<s;a++)r[a].getObjectsByProperty(e,t,n);return n}getWorldPosition(e){return this.updateWorldMatrix(!0,!1),e.setFromMatrixPosition(this.matrixWorld)}getWorldQuaternion(e){return this.updateWorldMatrix(!0,!1),this.matrixWorld.decompose(ir,e,Up),e}getWorldScale(e){return this.updateWorldMatrix(!0,!1),this.matrixWorld.decompose(ir,Op,e),e}getWorldDirection(e){this.updateWorldMatrix(!0,!1);let t=this.matrixWorld.elements;return e.set(t[8],t[9],t[10]).normalize()}raycast(){}traverse(e){e(this);let t=this.children;for(let n=0,r=t.length;n<r;n++)t[n].traverse(e)}traverseVisible(e){if(this.visible===!1)return;e(this);let t=this.children;for(let n=0,r=t.length;n<r;n++)t[n].traverseVisible(e)}traverseAncestors(e){let t=this.parent;t!==null&&(e(t),t.traverseAncestors(e))}updateMatrix(){this.matrix.compose(this.position,this.quaternion,this.scale),this.matrixWorldNeedsUpdate=!0}updateMatrixWorld(e){this.matrixAutoUpdate&&this.updateMatrix(),(this.matrixWorldNeedsUpdate||e)&&(this.parent===null?this.matrixWorld.copy(this.matrix):this.matrixWorld.multiplyMatrices(this.parent.matrixWorld,this.matrix),this.matrixWorldNeedsUpdate=!1,e=!0);let t=this.children;for(let n=0,r=t.length;n<r;n++){let a=t[n];(a.matrixWorldAutoUpdate===!0||e===!0)&&a.updateMatrixWorld(e)}}updateWorldMatrix(e,t){let n=this.parent;if(e===!0&&n!==null&&n.matrixWorldAutoUpdate===!0&&n.updateWorldMatrix(!0,!1),this.matrixAutoUpdate&&this.updateMatrix(),this.parent===null?this.matrixWorld.copy(this.matrix):this.matrixWorld.multiplyMatrices(this.parent.matrixWorld,this.matrix),t===!0){let r=this.children;for(let a=0,s=r.length;a<s;a++){let o=r[a];o.matrixWorldAutoUpdate===!0&&o.updateWorldMatrix(!1,!0)}}}toJSON(e){let t=e===void 0||typeof e=="string",n={};t&&(e={geometries:{},materials:{},textures:{},images:{},shapes:{},skeletons:{},animations:{},nodes:{}},n.metadata={version:4.6,type:"Object",generator:"Object3D.toJSON"});let r={};r.uuid=this.uuid,r.type=this.type,this.name!==""&&(r.name=this.name),this.castShadow===!0&&(r.castShadow=!0),this.receiveShadow===!0&&(r.receiveShadow=!0),this.visible===!1&&(r.visible=!1),this.frustumCulled===!1&&(r.frustumCulled=!1),this.renderOrder!==0&&(r.renderOrder=this.renderOrder),Object.keys(this.userData).length>0&&(r.userData=this.userData),r.layers=this.layers.mask,r.matrix=this.matrix.toArray(),r.up=this.up.toArray(),this.matrixAutoUpdate===!1&&(r.matrixAutoUpdate=!1),this.isInstancedMesh&&(r.type="InstancedMesh",r.count=this.count,r.instanceMatrix=this.instanceMatrix.toJSON(),this.instanceColor!==null&&(r.instanceColor=this.instanceColor.toJSON())),this.isBatchedMesh&&(r.type="BatchedMesh",r.perObjectFrustumCulled=this.perObjectFrustumCulled,r.sortObjects=this.sortObjects,r.drawRanges=this._drawRanges,r.reservedRanges=this._reservedRanges,r.visibility=this._visibility,r.active=this._active,r.bounds=this._bounds.map(o=>({boxInitialized:o.boxInitialized,boxMin:o.box.min.toArray(),boxMax:o.box.max.toArray(),sphereInitialized:o.sphereInitialized,sphereRadius:o.sphere.radius,sphereCenter:o.sphere.center.toArray()})),r.maxGeometryCount=this._maxGeometryCount,r.maxVertexCount=this._maxVertexCount,r.maxIndexCount=this._maxIndexCount,r.geometryInitialized=this._geometryInitialized,r.geometryCount=this._geometryCount,r.matricesTexture=this._matricesTexture.toJSON(e),this.boundingSphere!==null&&(r.boundingSphere={center:r.boundingSphere.center.toArray(),radius:r.boundingSphere.radius}),this.boundingBox!==null&&(r.boundingBox={min:r.boundingBox.min.toArray(),max:r.boundingBox.max.toArray()}));function a(o,l){return o[l.uuid]===void 0&&(o[l.uuid]=l.toJSON(e)),l.uuid}if(this.isScene)this.background&&(this.background.isColor?r.background=this.background.toJSON():this.background.isTexture&&(r.background=this.background.toJSON(e).uuid)),this.environment&&this.environment.isTexture&&this.environment.isRenderTargetTexture!==!0&&(r.environment=this.environment.toJSON(e).uuid);else if(this.isMesh||this.isLine||this.isPoints){r.geometry=a(e.geometries,this.geometry);let o=this.geometry.parameters;if(o!==void 0&&o.shapes!==void 0){let l=o.shapes;if(Array.isArray(l))for(let c=0,d=l.length;c<d;c++){let u=l[c];a(e.shapes,u)}else a(e.shapes,l)}}if(this.isSkinnedMesh&&(r.bindMode=this.bindMode,r.bindMatrix=this.bindMatrix.toArray(),this.skeleton!==void 0&&(a(e.skeletons,this.skeleton),r.skeleton=this.skeleton.uuid)),this.material!==void 0)if(Array.isArray(this.material)){let o=[];for(let l=0,c=this.material.length;l<c;l++)o.push(a(e.materials,this.material[l]));r.material=o}else r.material=a(e.materials,this.material);if(this.children.length>0){r.children=[];for(let o=0;o<this.children.length;o++)r.children.push(this.children[o].toJSON(e).object)}if(this.animations.length>0){r.animations=[];for(let o=0;o<this.animations.length;o++){let l=this.animations[o];r.animations.push(a(e.animations,l))}}if(t){let o=s(e.geometries),l=s(e.materials),c=s(e.textures),d=s(e.images),u=s(e.shapes),h=s(e.skeletons),p=s(e.animations),x=s(e.nodes);o.length>0&&(n.geometries=o),l.length>0&&(n.materials=l),c.length>0&&(n.textures=c),d.length>0&&(n.images=d),u.length>0&&(n.shapes=u),h.length>0&&(n.skeletons=h),p.length>0&&(n.animations=p),x.length>0&&(n.nodes=x)}return n.object=r,n;function s(o){let l=[];for(let c in o){let d=o[c];delete d.metadata,l.push(d)}return l}}clone(e){return new this.constructor().copy(this,e)}copy(e,t=!0){if(this.name=e.name,this.up.copy(e.up),this.position.copy(e.position),this.rotation.order=e.rotation.order,this.quaternion.copy(e.quaternion),this.scale.copy(e.scale),this.matrix.copy(e.matrix),this.matrixWorld.copy(e.matrixWorld),this.matrixAutoUpdate=e.matrixAutoUpdate,this.matrixWorldAutoUpdate=e.matrixWorldAutoUpdate,this.matrixWorldNeedsUpdate=e.matrixWorldNeedsUpdate,this.layers.mask=e.layers.mask,this.visible=e.visible,this.castShadow=e.castShadow,this.receiveShadow=e.receiveShadow,this.frustumCulled=e.frustumCulled,this.renderOrder=e.renderOrder,this.animations=e.animations.slice(),this.userData=JSON.parse(JSON.stringify(e.userData)),t===!0)for(let n=0;n<e.children.length;n++){let r=e.children[n];this.add(r.clone())}return this}};Ft.DEFAULT_UP=new D(0,1,0);Ft.DEFAULT_MATRIX_AUTO_UPDATE=!0;Ft.DEFAULT_MATRIX_WORLD_AUTO_UPDATE=!0;var nn=new D,Sn=new D,Rs=new D,Cn=new D,_i=new D,Mi=new D,xc=new D,Bs=new D,Ls=new D,Ds=new D,Vr=!1,Fi=class i{constructor(e=new D,t=new D,n=new D){this.a=e,this.b=t,this.c=n}static getNormal(e,t,n,r){r.subVectors(n,t),nn.subVectors(e,t),r.cross(nn);let a=r.lengthSq();return a>0?r.multiplyScalar(1/Math.sqrt(a)):r.set(0,0,0)}static getBarycoord(e,t,n,r,a){nn.subVectors(r,t),Sn.subVectors(n,t),Rs.subVectors(e,t);let s=nn.dot(nn),o=nn.dot(Sn),l=nn.dot(Rs),c=Sn.dot(Sn),d=Sn.dot(Rs),u=s*c-o*o;if(u===0)return a.set(0,0,0),null;let h=1/u,p=(c*l-o*d)*h,x=(s*d-o*l)*h;return a.set(1-p-x,x,p)}static containsPoint(e,t,n,r){return this.getBarycoord(e,t,n,r,Cn)===null?!1:Cn.x>=0&&Cn.y>=0&&Cn.x+Cn.y<=1}static getUV(e,t,n,r,a,s,o,l){return Vr===!1&&(console.warn("THREE.Triangle.getUV() has been renamed to THREE.Triangle.getInterpolation()."),Vr=!0),this.getInterpolation(e,t,n,r,a,s,o,l)}static getInterpolation(e,t,n,r,a,s,o,l){return this.getBarycoord(e,t,n,r,Cn)===null?(l.x=0,l.y=0,"z"in l&&(l.z=0),"w"in l&&(l.w=0),null):(l.setScalar(0),l.addScaledVector(a,Cn.x),l.addScaledVector(s,Cn.y),l.addScaledVector(o,Cn.z),l)}static isFrontFacing(e,t,n,r){return nn.subVectors(n,t),Sn.subVectors(e,t),nn.cross(Sn).dot(r)<0}set(e,t,n){return this.a.copy(e),this.b.copy(t),this.c.copy(n),this}setFromPointsAndIndices(e,t,n,r){return this.a.copy(e[t]),this.b.copy(e[n]),this.c.copy(e[r]),this}setFromAttributeAndIndices(e,t,n,r){return this.a.fromBufferAttribute(e,t),this.b.fromBufferAttribute(e,n),this.c.fromBufferAttribute(e,r),this}clone(){return new this.constructor().copy(this)}copy(e){return this.a.copy(e.a),this.b.copy(e.b),this.c.copy(e.c),this}getArea(){return nn.subVectors(this.c,this.b),Sn.subVectors(this.a,this.b),nn.cross(Sn).length()*.5}getMidpoint(e){return e.addVectors(this.a,this.b).add(this.c).multiplyScalar(1/3)}getNormal(e){return i.getNormal(this.a,this.b,this.c,e)}getPlane(e){return e.setFromCoplanarPoints(this.a,this.b,this.c)}getBarycoord(e,t){return i.getBarycoord(e,this.a,this.b,this.c,t)}getUV(e,t,n,r,a){return Vr===!1&&(console.warn("THREE.Triangle.getUV() has been renamed to THREE.Triangle.getInterpolation()."),Vr=!0),i.getInterpolation(e,this.a,this.b,this.c,t,n,r,a)}getInterpolation(e,t,n,r,a){return i.getInterpolation(e,this.a,this.b,this.c,t,n,r,a)}containsPoint(e){return i.containsPoint(e,this.a,this.b,this.c)}isFrontFacing(e){return i.isFrontFacing(this.a,this.b,this.c,e)}intersectsBox(e){return e.intersectsTriangle(this)}closestPointToPoint(e,t){let n=this.a,r=this.b,a=this.c,s,o;_i.subVectors(r,n),Mi.subVectors(a,n),Bs.subVectors(e,n);let l=_i.dot(Bs),c=Mi.dot(Bs);if(l<=0&&c<=0)return t.copy(n);Ls.subVectors(e,r);let d=_i.dot(Ls),u=Mi.dot(Ls);if(d>=0&&u<=d)return t.copy(r);let h=l*u-d*c;if(h<=0&&l>=0&&d<=0)return s=l/(l-d),t.copy(n).addScaledVector(_i,s);Ds.subVectors(e,a);let p=_i.dot(Ds),x=Mi.dot(Ds);if(x>=0&&p<=x)return t.copy(a);let y=p*c-l*x;if(y<=0&&c>=0&&x<=0)return o=c/(c-x),t.copy(n).addScaledVector(Mi,o);let f=d*x-p*u;if(f<=0&&u-d>=0&&p-x>=0)return xc.subVectors(a,r),o=(u-d)/(u-d+(p-x)),t.copy(r).addScaledVector(xc,o);let m=1/(f+y+h);return s=y*m,o=h*m,t.copy(n).addScaledVector(_i,s).addScaledVector(Mi,o)}equals(e){return e.a.equals(this.a)&&e.b.equals(this.b)&&e.c.equals(this.c)}},ud={aliceblue:15792383,antiquewhite:16444375,aqua:65535,aquamarine:8388564,azure:15794175,beige:16119260,bisque:16770244,black:0,blanchedalmond:16772045,blue:255,blueviolet:9055202,brown:10824234,burlywood:14596231,cadetblue:6266528,chartreuse:8388352,chocolate:13789470,coral:16744272,cornflowerblue:6591981,cornsilk:16775388,crimson:14423100,cyan:65535,darkblue:139,darkcyan:35723,darkgoldenrod:12092939,darkgray:11119017,darkgreen:25600,darkgrey:11119017,darkkhaki:12433259,darkmagenta:9109643,darkolivegreen:5597999,darkorange:16747520,darkorchid:10040012,darkred:9109504,darksalmon:15308410,darkseagreen:9419919,darkslateblue:4734347,darkslategray:3100495,darkslategrey:3100495,darkturquoise:52945,darkviolet:9699539,deeppink:16716947,deepskyblue:49151,dimgray:6908265,dimgrey:6908265,dodgerblue:2003199,firebrick:11674146,floralwhite:16775920,forestgreen:2263842,fuchsia:16711935,gainsboro:14474460,ghostwhite:16316671,gold:16766720,goldenrod:14329120,gray:8421504,green:32768,greenyellow:11403055,grey:8421504,honeydew:15794160,hotpink:16738740,indianred:13458524,indigo:4915330,ivory:16777200,khaki:15787660,lavender:15132410,lavenderblush:16773365,lawngreen:8190976,lemonchiffon:16775885,lightblue:11393254,lightcoral:15761536,lightcyan:14745599,lightgoldenrodyellow:16448210,lightgray:13882323,lightgreen:9498256,lightgrey:13882323,lightpink:16758465,lightsalmon:16752762,lightseagreen:2142890,lightskyblue:8900346,lightslategray:7833753,lightslategrey:7833753,lightsteelblue:11584734,lightyellow:16777184,lime:65280,limegreen:3329330,linen:16445670,magenta:16711935,maroon:8388608,mediumaquamarine:6737322,mediumblue:205,mediumorchid:12211667,mediumpurple:9662683,mediumseagreen:3978097,mediumslateblue:8087790,mediumspringgreen:64154,mediumturquoise:4772300,mediumvioletred:13047173,midnightblue:1644912,mintcream:16121850,mistyrose:16770273,moccasin:16770229,navajowhite:16768685,navy:128,oldlace:16643558,olive:8421376,olivedrab:7048739,orange:16753920,orangered:16729344,orchid:14315734,palegoldenrod:15657130,palegreen:10025880,paleturquoise:11529966,palevioletred:14381203,papayawhip:16773077,peachpuff:16767673,peru:13468991,pink:16761035,plum:14524637,powderblue:11591910,purple:8388736,rebeccapurple:6697881,red:16711680,rosybrown:12357519,royalblue:4286945,saddlebrown:9127187,salmon:16416882,sandybrown:16032864,seagreen:3050327,seashell:16774638,sienna:10506797,silver:12632256,skyblue:8900331,slateblue:6970061,slategray:7372944,slategrey:7372944,snow:16775930,springgreen:65407,steelblue:4620980,tan:13808780,teal:32896,thistle:14204888,tomato:16737095,turquoise:4251856,violet:15631086,wheat:16113331,white:16777215,whitesmoke:16119285,yellow:16776960,yellowgreen:10145074},In={h:0,s:0,l:0},Wr={h:0,s:0,l:0};function Is(i,e,t){return t<0&&(t+=1),t>1&&(t-=1),t<1/6?i+(e-i)*6*t:t<1/2?e:t<2/3?i+(e-i)*6*(2/3-t):i}var Ge=class{constructor(e,t,n){return this.isColor=!0,this.r=1,this.g=1,this.b=1,this.set(e,t,n)}set(e,t,n){if(t===void 0&&n===void 0){let r=e;r&&r.isColor?this.copy(r):typeof r=="number"?this.setHex(r):typeof r=="string"&&this.setStyle(r)}else this.setRGB(e,t,n);return this}setScalar(e){return this.r=e,this.g=e,this.b=e,this}setHex(e,t=St){return e=Math.floor(e),this.r=(e>>16&255)/255,this.g=(e>>8&255)/255,this.b=(e&255)/255,je.toWorkingColorSpace(this,t),this}setRGB(e,t,n,r=je.workingColorSpace){return this.r=e,this.g=t,this.b=n,je.toWorkingColorSpace(this,r),this}setHSL(e,t,n,r=je.workingColorSpace){if(e=Do(e,1),t=_t(t,0,1),n=_t(n,0,1),t===0)this.r=this.g=this.b=n;else{let a=n<=.5?n*(1+t):n+t-n*t,s=2*n-a;this.r=Is(s,a,e+1/3),this.g=Is(s,a,e),this.b=Is(s,a,e-1/3)}return je.toWorkingColorSpace(this,r),this}setStyle(e,t=St){function n(a){a!==void 0&&parseFloat(a)<1&&console.warn("THREE.Color: Alpha component of "+e+" will be ignored.")}let r;if(r=/^(\w+)\(([^\)]*)\)/.exec(e)){let a,s=r[1],o=r[2];switch(s){case"rgb":case"rgba":if(a=/^\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*(?:,\s*(\d*\.?\d+)\s*)?$/.exec(o))return n(a[4]),this.setRGB(Math.min(255,parseInt(a[1],10))/255,Math.min(255,parseInt(a[2],10))/255,Math.min(255,parseInt(a[3],10))/255,t);if(a=/^\s*(\d+)\%\s*,\s*(\d+)\%\s*,\s*(\d+)\%\s*(?:,\s*(\d*\.?\d+)\s*)?$/.exec(o))return n(a[4]),this.setRGB(Math.min(100,parseInt(a[1],10))/100,Math.min(100,parseInt(a[2],10))/100,Math.min(100,parseInt(a[3],10))/100,t);break;case"hsl":case"hsla":if(a=/^\s*(\d*\.?\d+)\s*,\s*(\d*\.?\d+)\%\s*,\s*(\d*\.?\d+)\%\s*(?:,\s*(\d*\.?\d+)\s*)?$/.exec(o))return n(a[4]),this.setHSL(parseFloat(a[1])/360,parseFloat(a[2])/100,parseFloat(a[3])/100,t);break;default:console.warn("THREE.Color: Unknown color model "+e)}}else if(r=/^\#([A-Fa-f\d]+)$/.exec(e)){let a=r[1],s=a.length;if(s===3)return this.setRGB(parseInt(a.charAt(0),16)/15,parseInt(a.charAt(1),16)/15,parseInt(a.charAt(2),16)/15,t);if(s===6)return this.setHex(parseInt(a,16),t);console.warn("THREE.Color: Invalid hex color "+e)}else if(e&&e.length>0)return this.setColorName(e,t);return this}setColorName(e,t=St){let n=ud[e.toLowerCase()];return n!==void 0?this.setHex(n,t):console.warn("THREE.Color: Unknown color "+e),this}clone(){return new this.constructor(this.r,this.g,this.b)}copy(e){return this.r=e.r,this.g=e.g,this.b=e.b,this}copySRGBToLinear(e){return this.r=Oi(e.r),this.g=Oi(e.g),this.b=Oi(e.b),this}copyLinearToSRGB(e){return this.r=Cs(e.r),this.g=Cs(e.g),this.b=Cs(e.b),this}convertSRGBToLinear(){return this.copySRGBToLinear(this),this}convertLinearToSRGB(){return this.copyLinearToSRGB(this),this}getHex(e=St){return je.fromWorkingColorSpace(vt.copy(this),e),Math.round(_t(vt.r*255,0,255))*65536+Math.round(_t(vt.g*255,0,255))*256+Math.round(_t(vt.b*255,0,255))}getHexString(e=St){return("000000"+this.getHex(e).toString(16)).slice(-6)}getHSL(e,t=je.workingColorSpace){je.fromWorkingColorSpace(vt.copy(this),t);let n=vt.r,r=vt.g,a=vt.b,s=Math.max(n,r,a),o=Math.min(n,r,a),l,c,d=(o+s)/2;if(o===s)l=0,c=0;else{let u=s-o;switch(c=d<=.5?u/(s+o):u/(2-s-o),s){case n:l=(r-a)/u+(r<a?6:0);break;case r:l=(a-n)/u+2;break;case a:l=(n-r)/u+4;break}l/=6}return e.h=l,e.s=c,e.l=d,e}getRGB(e,t=je.workingColorSpace){return je.fromWorkingColorSpace(vt.copy(this),t),e.r=vt.r,e.g=vt.g,e.b=vt.b,e}getStyle(e=St){je.fromWorkingColorSpace(vt.copy(this),e);let t=vt.r,n=vt.g,r=vt.b;return e!==St?`color(${e} ${t.toFixed(3)} ${n.toFixed(3)} ${r.toFixed(3)})`:`rgb(${Math.round(t*255)},${Math.round(n*255)},${Math.round(r*255)})`}offsetHSL(e,t,n){return this.getHSL(In),this.setHSL(In.h+e,In.s+t,In.l+n)}add(e){return this.r+=e.r,this.g+=e.g,this.b+=e.b,this}addColors(e,t){return this.r=e.r+t.r,this.g=e.g+t.g,this.b=e.b+t.b,this}addScalar(e){return this.r+=e,this.g+=e,this.b+=e,this}sub(e){return this.r=Math.max(0,this.r-e.r),this.g=Math.max(0,this.g-e.g),this.b=Math.max(0,this.b-e.b),this}multiply(e){return this.r*=e.r,this.g*=e.g,this.b*=e.b,this}multiplyScalar(e){return this.r*=e,this.g*=e,this.b*=e,this}lerp(e,t){return this.r+=(e.r-this.r)*t,this.g+=(e.g-this.g)*t,this.b+=(e.b-this.b)*t,this}lerpColors(e,t,n){return this.r=e.r+(t.r-e.r)*n,this.g=e.g+(t.g-e.g)*n,this.b=e.b+(t.b-e.b)*n,this}lerpHSL(e,t){this.getHSL(In),e.getHSL(Wr);let n=lr(In.h,Wr.h,t),r=lr(In.s,Wr.s,t),a=lr(In.l,Wr.l,t);return this.setHSL(n,r,a),this}setFromVector3(e){return this.r=e.x,this.g=e.y,this.b=e.z,this}applyMatrix3(e){let t=this.r,n=this.g,r=this.b,a=e.elements;return this.r=a[0]*t+a[3]*n+a[6]*r,this.g=a[1]*t+a[4]*n+a[7]*r,this.b=a[2]*t+a[5]*n+a[8]*r,this}equals(e){return e.r===this.r&&e.g===this.g&&e.b===this.b}fromArray(e,t=0){return this.r=e[t],this.g=e[t+1],this.b=e[t+2],this}toArray(e=[],t=0){return e[t]=this.r,e[t+1]=this.g,e[t+2]=this.b,e}fromBufferAttribute(e,t){return this.r=e.getX(t),this.g=e.getY(t),this.b=e.getZ(t),this}toJSON(){return this.getHex()}*[Symbol.iterator](){yield this.r,yield this.g,yield this.b}},vt=new Ge;Ge.NAMES=ud;var zp=0,Hn=class extends hn{constructor(){super(),this.isMaterial=!0,Object.defineProperty(this,"id",{value:zp++}),this.uuid=Yi(),this.name="",this.type="Material",this.blending=Ui,this.side=Un,this.vertexColors=!1,this.opacity=1,this.transparent=!1,this.alphaHash=!1,this.blendSrc=Ws,this.blendDst=qs,this.blendEquation=Qn,this.blendSrcAlpha=null,this.blendDstAlpha=null,this.blendEquationAlpha=null,this.blendColor=new Ge(0,0,0),this.blendAlpha=0,this.depthFunc=oa,this.depthTest=!0,this.depthWrite=!0,this.stencilWriteMask=255,this.stencilFunc=nc,this.stencilRef=0,this.stencilFuncMask=255,this.stencilFail=gi,this.stencilZFail=gi,this.stencilZPass=gi,this.stencilWrite=!1,this.clippingPlanes=null,this.clipIntersection=!1,this.clipShadows=!1,this.shadowSide=null,this.colorWrite=!0,this.precision=null,this.polygonOffset=!1,this.polygonOffsetFactor=0,this.polygonOffsetUnits=0,this.dithering=!1,this.alphaToCoverage=!1,this.premultipliedAlpha=!1,this.forceSinglePass=!1,this.visible=!0,this.toneMapped=!0,this.userData={},this.version=0,this._alphaTest=0}get alphaTest(){return this._alphaTest}set alphaTest(e){this._alphaTest>0!=e>0&&this.version++,this._alphaTest=e}onBuild(){}onBeforeRender(){}onBeforeCompile(){}customProgramCacheKey(){return this.onBeforeCompile.toString()}setValues(e){if(e!==void 0)for(let t in e){let n=e[t];if(n===void 0){console.warn(`THREE.Material: parameter '${t}' has value of undefined.`);continue}let r=this[t];if(r===void 0){console.warn(`THREE.Material: '${t}' is not a property of THREE.${this.type}.`);continue}r&&r.isColor?r.set(n):r&&r.isVector3&&n&&n.isVector3?r.copy(n):this[t]=n}}toJSON(e){let t=e===void 0||typeof e=="string";t&&(e={textures:{},images:{}});let n={metadata:{version:4.6,type:"Material",generator:"Material.toJSON"}};n.uuid=this.uuid,n.type=this.type,this.name!==""&&(n.name=this.name),this.color&&this.color.isColor&&(n.color=this.color.getHex()),this.roughness!==void 0&&(n.roughness=this.roughness),this.metalness!==void 0&&(n.metalness=this.metalness),this.sheen!==void 0&&(n.sheen=this.sheen),this.sheenColor&&this.sheenColor.isColor&&(n.sheenColor=this.sheenColor.getHex()),this.sheenRoughness!==void 0&&(n.sheenRoughness=this.sheenRoughness),this.emissive&&this.emissive.isColor&&(n.emissive=this.emissive.getHex()),this.emissiveIntensity&&this.emissiveIntensity!==1&&(n.emissiveIntensity=this.emissiveIntensity),this.specular&&this.specular.isColor&&(n.specular=this.specular.getHex()),this.specularIntensity!==void 0&&(n.specularIntensity=this.specularIntensity),this.specularColor&&this.specularColor.isColor&&(n.specularColor=this.specularColor.getHex()),this.shininess!==void 0&&(n.shininess=this.shininess),this.clearcoat!==void 0&&(n.clearcoat=this.clearcoat),this.clearcoatRoughness!==void 0&&(n.clearcoatRoughness=this.clearcoatRoughness),this.clearcoatMap&&this.clearcoatMap.isTexture&&(n.clearcoatMap=this.clearcoatMap.toJSON(e).uuid),this.clearcoatRoughnessMap&&this.clearcoatRoughnessMap.isTexture&&(n.clearcoatRoughnessMap=this.clearcoatRoughnessMap.toJSON(e).uuid),this.clearcoatNormalMap&&this.clearcoatNormalMap.isTexture&&(n.clearcoatNormalMap=this.clearcoatNormalMap.toJSON(e).uuid,n.clearcoatNormalScale=this.clearcoatNormalScale.toArray()),this.iridescence!==void 0&&(n.iridescence=this.iridescence),this.iridescenceIOR!==void 0&&(n.iridescenceIOR=this.iridescenceIOR),this.iridescenceThicknessRange!==void 0&&(n.iridescenceThicknessRange=this.iridescenceThicknessRange),this.iridescenceMap&&this.iridescenceMap.isTexture&&(n.iridescenceMap=this.iridescenceMap.toJSON(e).uuid),this.iridescenceThicknessMap&&this.iridescenceThicknessMap.isTexture&&(n.iridescenceThicknessMap=this.iridescenceThicknessMap.toJSON(e).uuid),this.anisotropy!==void 0&&(n.anisotropy=this.anisotropy),this.anisotropyRotation!==void 0&&(n.anisotropyRotation=this.anisotropyRotation),this.anisotropyMap&&this.anisotropyMap.isTexture&&(n.anisotropyMap=this.anisotropyMap.toJSON(e).uuid),this.map&&this.map.isTexture&&(n.map=this.map.toJSON(e).uuid),this.matcap&&this.matcap.isTexture&&(n.matcap=this.matcap.toJSON(e).uuid),this.alphaMap&&this.alphaMap.isTexture&&(n.alphaMap=this.alphaMap.toJSON(e).uuid),this.lightMap&&this.lightMap.isTexture&&(n.lightMap=this.lightMap.toJSON(e).uuid,n.lightMapIntensity=this.lightMapIntensity),this.aoMap&&this.aoMap.isTexture&&(n.aoMap=this.aoMap.toJSON(e).uuid,n.aoMapIntensity=this.aoMapIntensity),this.bumpMap&&this.bumpMap.isTexture&&(n.bumpMap=this.bumpMap.toJSON(e).uuid,n.bumpScale=this.bumpScale),this.normalMap&&this.normalMap.isTexture&&(n.normalMap=this.normalMap.toJSON(e).uuid,n.normalMapType=this.normalMapType,n.normalScale=this.normalScale.toArray()),this.displacementMap&&this.displacementMap.isTexture&&(n.displacementMap=this.displacementMap.toJSON(e).uuid,n.displacementScale=this.displacementScale,n.displacementBias=this.displacementBias),this.roughnessMap&&this.roughnessMap.isTexture&&(n.roughnessMap=this.roughnessMap.toJSON(e).uuid),this.metalnessMap&&this.metalnessMap.isTexture&&(n.metalnessMap=this.metalnessMap.toJSON(e).uuid),this.emissiveMap&&this.emissiveMap.isTexture&&(n.emissiveMap=this.emissiveMap.toJSON(e).uuid),this.specularMap&&this.specularMap.isTexture&&(n.specularMap=this.specularMap.toJSON(e).uuid),this.specularIntensityMap&&this.specularIntensityMap.isTexture&&(n.specularIntensityMap=this.specularIntensityMap.toJSON(e).uuid),this.specularColorMap&&this.specularColorMap.isTexture&&(n.specularColorMap=this.specularColorMap.toJSON(e).uuid),this.envMap&&this.envMap.isTexture&&(n.envMap=this.envMap.toJSON(e).uuid,this.combine!==void 0&&(n.combine=this.combine)),this.envMapIntensity!==void 0&&(n.envMapIntensity=this.envMapIntensity),this.reflectivity!==void 0&&(n.reflectivity=this.reflectivity),this.refractionRatio!==void 0&&(n.refractionRatio=this.refractionRatio),this.gradientMap&&this.gradientMap.isTexture&&(n.gradientMap=this.gradientMap.toJSON(e).uuid),this.transmission!==void 0&&(n.transmission=this.transmission),this.transmissionMap&&this.transmissionMap.isTexture&&(n.transmissionMap=this.transmissionMap.toJSON(e).uuid),this.thickness!==void 0&&(n.thickness=this.thickness),this.thicknessMap&&this.thicknessMap.isTexture&&(n.thicknessMap=this.thicknessMap.toJSON(e).uuid),this.attenuationDistance!==void 0&&this.attenuationDistance!==1/0&&(n.attenuationDistance=this.attenuationDistance),this.attenuationColor!==void 0&&(n.attenuationColor=this.attenuationColor.getHex()),this.size!==void 0&&(n.size=this.size),this.shadowSide!==null&&(n.shadowSide=this.shadowSide),this.sizeAttenuation!==void 0&&(n.sizeAttenuation=this.sizeAttenuation),this.blending!==Ui&&(n.blending=this.blending),this.side!==Un&&(n.side=this.side),this.vertexColors===!0&&(n.vertexColors=!0),this.opacity<1&&(n.opacity=this.opacity),this.transparent===!0&&(n.transparent=!0),this.blendSrc!==Ws&&(n.blendSrc=this.blendSrc),this.blendDst!==qs&&(n.blendDst=this.blendDst),this.blendEquation!==Qn&&(n.blendEquation=this.blendEquation),this.blendSrcAlpha!==null&&(n.blendSrcAlpha=this.blendSrcAlpha),this.blendDstAlpha!==null&&(n.blendDstAlpha=this.blendDstAlpha),this.blendEquationAlpha!==null&&(n.blendEquationAlpha=this.blendEquationAlpha),this.blendColor&&this.blendColor.isColor&&(n.blendColor=this.blendColor.getHex()),this.blendAlpha!==0&&(n.blendAlpha=this.blendAlpha),this.depthFunc!==oa&&(n.depthFunc=this.depthFunc),this.depthTest===!1&&(n.depthTest=this.depthTest),this.depthWrite===!1&&(n.depthWrite=this.depthWrite),this.colorWrite===!1&&(n.colorWrite=this.colorWrite),this.stencilWriteMask!==255&&(n.stencilWriteMask=this.stencilWriteMask),this.stencilFunc!==nc&&(n.stencilFunc=this.stencilFunc),this.stencilRef!==0&&(n.stencilRef=this.stencilRef),this.stencilFuncMask!==255&&(n.stencilFuncMask=this.stencilFuncMask),this.stencilFail!==gi&&(n.stencilFail=this.stencilFail),this.stencilZFail!==gi&&(n.stencilZFail=this.stencilZFail),this.stencilZPass!==gi&&(n.stencilZPass=this.stencilZPass),this.stencilWrite===!0&&(n.stencilWrite=this.stencilWrite),this.rotation!==void 0&&this.rotation!==0&&(n.rotation=this.rotation),this.polygonOffset===!0&&(n.polygonOffset=!0),this.polygonOffsetFactor!==0&&(n.polygonOffsetFactor=this.polygonOffsetFactor),this.polygonOffsetUnits!==0&&(n.polygonOffsetUnits=this.polygonOffsetUnits),this.linewidth!==void 0&&this.linewidth!==1&&(n.linewidth=this.linewidth),this.dashSize!==void 0&&(n.dashSize=this.dashSize),this.gapSize!==void 0&&(n.gapSize=this.gapSize),this.scale!==void 0&&(n.scale=this.scale),this.dithering===!0&&(n.dithering=!0),this.alphaTest>0&&(n.alphaTest=this.alphaTest),this.alphaHash===!0&&(n.alphaHash=!0),this.alphaToCoverage===!0&&(n.alphaToCoverage=!0),this.premultipliedAlpha===!0&&(n.premultipliedAlpha=!0),this.forceSinglePass===!0&&(n.forceSinglePass=!0),this.wireframe===!0&&(n.wireframe=!0),this.wireframeLinewidth>1&&(n.wireframeLinewidth=this.wireframeLinewidth),this.wireframeLinecap!=="round"&&(n.wireframeLinecap=this.wireframeLinecap),this.wireframeLinejoin!=="round"&&(n.wireframeLinejoin=this.wireframeLinejoin),this.flatShading===!0&&(n.flatShading=!0),this.visible===!1&&(n.visible=!1),this.toneMapped===!1&&(n.toneMapped=!1),this.fog===!1&&(n.fog=!1),Object.keys(this.userData).length>0&&(n.userData=this.userData);function r(a){let s=[];for(let o in a){let l=a[o];delete l.metadata,s.push(l)}return s}if(t){let a=r(e.textures),s=r(e.images);a.length>0&&(n.textures=a),s.length>0&&(n.images=s)}return n}clone(){return new this.constructor().copy(this)}copy(e){this.name=e.name,this.blending=e.blending,this.side=e.side,this.vertexColors=e.vertexColors,this.opacity=e.opacity,this.transparent=e.transparent,this.blendSrc=e.blendSrc,this.blendDst=e.blendDst,this.blendEquation=e.blendEquation,this.blendSrcAlpha=e.blendSrcAlpha,this.blendDstAlpha=e.blendDstAlpha,this.blendEquationAlpha=e.blendEquationAlpha,this.blendColor.copy(e.blendColor),this.blendAlpha=e.blendAlpha,this.depthFunc=e.depthFunc,this.depthTest=e.depthTest,this.depthWrite=e.depthWrite,this.stencilWriteMask=e.stencilWriteMask,this.stencilFunc=e.stencilFunc,this.stencilRef=e.stencilRef,this.stencilFuncMask=e.stencilFuncMask,this.stencilFail=e.stencilFail,this.stencilZFail=e.stencilZFail,this.stencilZPass=e.stencilZPass,this.stencilWrite=e.stencilWrite;let t=e.clippingPlanes,n=null;if(t!==null){let r=t.length;n=new Array(r);for(let a=0;a!==r;++a)n[a]=t[a].clone()}return this.clippingPlanes=n,this.clipIntersection=e.clipIntersection,this.clipShadows=e.clipShadows,this.shadowSide=e.shadowSide,this.colorWrite=e.colorWrite,this.precision=e.precision,this.polygonOffset=e.polygonOffset,this.polygonOffsetFactor=e.polygonOffsetFactor,this.polygonOffsetUnits=e.polygonOffsetUnits,this.dithering=e.dithering,this.alphaTest=e.alphaTest,this.alphaHash=e.alphaHash,this.alphaToCoverage=e.alphaToCoverage,this.premultipliedAlpha=e.premultipliedAlpha,this.forceSinglePass=e.forceSinglePass,this.visible=e.visible,this.toneMapped=e.toneMapped,this.userData=JSON.parse(JSON.stringify(e.userData)),this}dispose(){this.dispatchEvent({type:"dispose"})}set needsUpdate(e){e===!0&&this.version++}},Gt=class extends Hn{constructor(e){super(),this.isMeshBasicMaterial=!0,this.type="MeshBasicMaterial",this.color=new Ge(16777215),this.map=null,this.lightMap=null,this.lightMapIntensity=1,this.aoMap=null,this.aoMapIntensity=1,this.specularMap=null,this.alphaMap=null,this.envMap=null,this.combine=To,this.reflectivity=1,this.refractionRatio=.98,this.wireframe=!1,this.wireframeLinewidth=1,this.wireframeLinecap="round",this.wireframeLinejoin="round",this.fog=!0,this.setValues(e)}copy(e){return super.copy(e),this.color.copy(e.color),this.map=e.map,this.lightMap=e.lightMap,this.lightMapIntensity=e.lightMapIntensity,this.aoMap=e.aoMap,this.aoMapIntensity=e.aoMapIntensity,this.specularMap=e.specularMap,this.alphaMap=e.alphaMap,this.envMap=e.envMap,this.combine=e.combine,this.reflectivity=e.reflectivity,this.refractionRatio=e.refractionRatio,this.wireframe=e.wireframe,this.wireframeLinewidth=e.wireframeLinewidth,this.wireframeLinecap=e.wireframeLinecap,this.wireframeLinejoin=e.wireframeLinejoin,this.fog=e.fog,this}};var dt=new D,qr=new Ae,rt=class{constructor(e,t,n=!1){if(Array.isArray(e))throw new TypeError("THREE.BufferAttribute: array should be a Typed Array.");this.isBufferAttribute=!0,this.name="",this.array=e,this.itemSize=t,this.count=e!==void 0?e.length/t:0,this.normalized=n,this.usage=ic,this._updateRange={offset:0,count:-1},this.updateRanges=[],this.gpuType=Fn,this.version=0}onUploadCallback(){}set needsUpdate(e){e===!0&&this.version++}get updateRange(){return console.warn("THREE.BufferAttribute: updateRange() is deprecated and will be removed in r169. Use addUpdateRange() instead."),this._updateRange}setUsage(e){return this.usage=e,this}addUpdateRange(e,t){this.updateRanges.push({start:e,count:t})}clearUpdateRanges(){this.updateRanges.length=0}copy(e){return this.name=e.name,this.array=new e.array.constructor(e.array),this.itemSize=e.itemSize,this.count=e.count,this.normalized=e.normalized,this.usage=e.usage,this.gpuType=e.gpuType,this}copyAt(e,t,n){e*=this.itemSize,n*=t.itemSize;for(let r=0,a=this.itemSize;r<a;r++)this.array[e+r]=t.array[n+r];return this}copyArray(e){return this.array.set(e),this}applyMatrix3(e){if(this.itemSize===2)for(let t=0,n=this.count;t<n;t++)qr.fromBufferAttribute(this,t),qr.applyMatrix3(e),this.setXY(t,qr.x,qr.y);else if(this.itemSize===3)for(let t=0,n=this.count;t<n;t++)dt.fromBufferAttribute(this,t),dt.applyMatrix3(e),this.setXYZ(t,dt.x,dt.y,dt.z);return this}applyMatrix4(e){for(let t=0,n=this.count;t<n;t++)dt.fromBufferAttribute(this,t),dt.applyMatrix4(e),this.setXYZ(t,dt.x,dt.y,dt.z);return this}applyNormalMatrix(e){for(let t=0,n=this.count;t<n;t++)dt.fromBufferAttribute(this,t),dt.applyNormalMatrix(e),this.setXYZ(t,dt.x,dt.y,dt.z);return this}transformDirection(e){for(let t=0,n=this.count;t<n;t++)dt.fromBufferAttribute(this,t),dt.transformDirection(e),this.setXYZ(t,dt.x,dt.y,dt.z);return this}set(e,t=0){return this.array.set(e,t),this}getComponent(e,t){let n=this.array[e*this.itemSize+t];return this.normalized&&(n=Pi(n,this.array)),n}setComponent(e,t,n){return this.normalized&&(n=Lt(n,this.array)),this.array[e*this.itemSize+t]=n,this}getX(e){let t=this.array[e*this.itemSize];return this.normalized&&(t=Pi(t,this.array)),t}setX(e,t){return this.normalized&&(t=Lt(t,this.array)),this.array[e*this.itemSize]=t,this}getY(e){let t=this.array[e*this.itemSize+1];return this.normalized&&(t=Pi(t,this.array)),t}setY(e,t){return this.normalized&&(t=Lt(t,this.array)),this.array[e*this.itemSize+1]=t,this}getZ(e){let t=this.array[e*this.itemSize+2];return this.normalized&&(t=Pi(t,this.array)),t}setZ(e,t){return this.normalized&&(t=Lt(t,this.array)),this.array[e*this.itemSize+2]=t,this}getW(e){let t=this.array[e*this.itemSize+3];return this.normalized&&(t=Pi(t,this.array)),t}setW(e,t){return this.normalized&&(t=Lt(t,this.array)),this.array[e*this.itemSize+3]=t,this}setXY(e,t,n){return e*=this.itemSize,this.normalized&&(t=Lt(t,this.array),n=Lt(n,this.array)),this.array[e+0]=t,this.array[e+1]=n,this}setXYZ(e,t,n,r){return e*=this.itemSize,this.normalized&&(t=Lt(t,this.array),n=Lt(n,this.array),r=Lt(r,this.array)),this.array[e+0]=t,this.array[e+1]=n,this.array[e+2]=r,this}setXYZW(e,t,n,r,a){return e*=this.itemSize,this.normalized&&(t=Lt(t,this.array),n=Lt(n,this.array),r=Lt(r,this.array),a=Lt(a,this.array)),this.array[e+0]=t,this.array[e+1]=n,this.array[e+2]=r,this.array[e+3]=a,this}onUpload(e){return this.onUploadCallback=e,this}clone(){return new this.constructor(this.array,this.itemSize).copy(this)}toJSON(){let e={itemSize:this.itemSize,type:this.array.constructor.name,array:Array.from(this.array),normalized:this.normalized};return this.name!==""&&(e.name=this.name),this.usage!==ic&&(e.usage=this.usage),e}};var mr=class extends rt{constructor(e,t,n){super(new Uint16Array(e),t,n)}};var ba=class extends rt{constructor(e,t,n){super(new Uint32Array(e),t,n)}};var Xt=class extends rt{constructor(e,t,n){super(new Float32Array(e),t,n)}};var Vp=0,jt=new Ke,Ps=new Ft,wi=new D,qt=new _n,rr=new _n,xt=new D,wt=class i extends hn{constructor(){super(),this.isBufferGeometry=!0,Object.defineProperty(this,"id",{value:Vp++}),this.uuid=Yi(),this.name="",this.type="BufferGeometry",this.index=null,this.attributes={},this.morphAttributes={},this.morphTargetsRelative=!1,this.groups=[],this.boundingBox=null,this.boundingSphere=null,this.drawRange={start:0,count:1/0},this.userData={}}getIndex(){return this.index}setIndex(e){return Array.isArray(e)?this.index=new(dd(e)?ba:mr)(e,1):this.index=e,this}getAttribute(e){return this.attributes[e]}setAttribute(e,t){return this.attributes[e]=t,this}deleteAttribute(e){return delete this.attributes[e],this}hasAttribute(e){return this.attributes[e]!==void 0}addGroup(e,t,n=0){this.groups.push({start:e,count:t,materialIndex:n})}clearGroups(){this.groups=[]}setDrawRange(e,t){this.drawRange.start=e,this.drawRange.count=t}applyMatrix4(e){let t=this.attributes.position;t!==void 0&&(t.applyMatrix4(e),t.needsUpdate=!0);let n=this.attributes.normal;if(n!==void 0){let a=new Ue().getNormalMatrix(e);n.applyNormalMatrix(a),n.needsUpdate=!0}let r=this.attributes.tangent;return r!==void 0&&(r.transformDirection(e),r.needsUpdate=!0),this.boundingBox!==null&&this.computeBoundingBox(),this.boundingSphere!==null&&this.computeBoundingSphere(),this}applyQuaternion(e){return jt.makeRotationFromQuaternion(e),this.applyMatrix4(jt),this}rotateX(e){return jt.makeRotationX(e),this.applyMatrix4(jt),this}rotateY(e){return jt.makeRotationY(e),this.applyMatrix4(jt),this}rotateZ(e){return jt.makeRotationZ(e),this.applyMatrix4(jt),this}translate(e,t,n){return jt.makeTranslation(e,t,n),this.applyMatrix4(jt),this}scale(e,t,n){return jt.makeScale(e,t,n),this.applyMatrix4(jt),this}lookAt(e){return Ps.lookAt(e),Ps.updateMatrix(),this.applyMatrix4(Ps.matrix),this}center(){return this.computeBoundingBox(),this.boundingBox.getCenter(wi).negate(),this.translate(wi.x,wi.y,wi.z),this}setFromPoints(e){let t=[];for(let n=0,r=e.length;n<r;n++){let a=e[n];t.push(a.x,a.y,a.z||0)}return this.setAttribute("position",new Xt(t,3)),this}computeBoundingBox(){this.boundingBox===null&&(this.boundingBox=new _n);let e=this.attributes.position,t=this.morphAttributes.position;if(e&&e.isGLBufferAttribute){console.error('THREE.BufferGeometry.computeBoundingBox(): GLBufferAttribute requires a manual bounding box. Alternatively set "mesh.frustumCulled" to "false".',this),this.boundingBox.set(new D(-1/0,-1/0,-1/0),new D(1/0,1/0,1/0));return}if(e!==void 0){if(this.boundingBox.setFromBufferAttribute(e),t)for(let n=0,r=t.length;n<r;n++){let a=t[n];qt.setFromBufferAttribute(a),this.morphTargetsRelative?(xt.addVectors(this.boundingBox.min,qt.min),this.boundingBox.expandByPoint(xt),xt.addVectors(this.boundingBox.max,qt.max),this.boundingBox.expandByPoint(xt)):(this.boundingBox.expandByPoint(qt.min),this.boundingBox.expandByPoint(qt.max))}}else this.boundingBox.makeEmpty();(isNaN(this.boundingBox.min.x)||isNaN(this.boundingBox.min.y)||isNaN(this.boundingBox.min.z))&&console.error('THREE.BufferGeometry.computeBoundingBox(): Computed min/max have NaN values. The "position" attribute is likely to have NaN values.',this)}computeBoundingSphere(){this.boundingSphere===null&&(this.boundingSphere=new Mn);let e=this.attributes.position,t=this.morphAttributes.position;if(e&&e.isGLBufferAttribute){console.error('THREE.BufferGeometry.computeBoundingSphere(): GLBufferAttribute requires a manual bounding sphere. Alternatively set "mesh.frustumCulled" to "false".',this),this.boundingSphere.set(new D,1/0);return}if(e){let n=this.boundingSphere.center;if(qt.setFromBufferAttribute(e),t)for(let a=0,s=t.length;a<s;a++){let o=t[a];rr.setFromBufferAttribute(o),this.morphTargetsRelative?(xt.addVectors(qt.min,rr.min),qt.expandByPoint(xt),xt.addVectors(qt.max,rr.max),qt.expandByPoint(xt)):(qt.expandByPoint(rr.min),qt.expandByPoint(rr.max))}qt.getCenter(n);let r=0;for(let a=0,s=e.count;a<s;a++)xt.fromBufferAttribute(e,a),r=Math.max(r,n.distanceToSquared(xt));if(t)for(let a=0,s=t.length;a<s;a++){let o=t[a],l=this.morphTargetsRelative;for(let c=0,d=o.count;c<d;c++)xt.fromBufferAttribute(o,c),l&&(wi.fromBufferAttribute(e,c),xt.add(wi)),r=Math.max(r,n.distanceToSquared(xt))}this.boundingSphere.radius=Math.sqrt(r),isNaN(this.boundingSphere.radius)&&console.error('THREE.BufferGeometry.computeBoundingSphere(): Computed radius is NaN. The "position" attribute is likely to have NaN values.',this)}}computeTangents(){let e=this.index,t=this.attributes;if(e===null||t.position===void 0||t.normal===void 0||t.uv===void 0){console.error("THREE.BufferGeometry: .computeTangents() failed. Missing required attributes (index, position, normal or uv)");return}let n=e.array,r=t.position.array,a=t.normal.array,s=t.uv.array,o=r.length/3;this.hasAttribute("tangent")===!1&&this.setAttribute("tangent",new rt(new Float32Array(4*o),4));let l=this.getAttribute("tangent").array,c=[],d=[];for(let v=0;v<o;v++)c[v]=new D,d[v]=new D;let u=new D,h=new D,p=new D,x=new Ae,y=new Ae,f=new Ae,m=new D,C=new D;function g(v,P,G){u.fromArray(r,v*3),h.fromArray(r,P*3),p.fromArray(r,G*3),x.fromArray(s,v*2),y.fromArray(s,P*2),f.fromArray(s,G*2),h.sub(u),p.sub(u),y.sub(x),f.sub(x);let $=1/(y.x*f.y-f.x*y.y);isFinite($)&&(m.copy(h).multiplyScalar(f.y).addScaledVector(p,-y.y).multiplyScalar($),C.copy(p).multiplyScalar(y.x).addScaledVector(h,-f.x).multiplyScalar($),c[v].add(m),c[P].add(m),c[G].add(m),d[v].add(C),d[P].add(C),d[G].add(C))}let _=this.groups;_.length===0&&(_=[{start:0,count:n.length}]);for(let v=0,P=_.length;v<P;++v){let G=_[v],$=G.start,L=G.count;for(let N=$,V=$+L;N<V;N+=3)g(n[N+0],n[N+1],n[N+2])}let R=new D,A=new D,w=new D,I=new D;function S(v){w.fromArray(a,v*3),I.copy(w);let P=c[v];R.copy(P),R.sub(w.multiplyScalar(w.dot(P))).normalize(),A.crossVectors(I,P);let $=A.dot(d[v])<0?-1:1;l[v*4]=R.x,l[v*4+1]=R.y,l[v*4+2]=R.z,l[v*4+3]=$}for(let v=0,P=_.length;v<P;++v){let G=_[v],$=G.start,L=G.count;for(let N=$,V=$+L;N<V;N+=3)S(n[N+0]),S(n[N+1]),S(n[N+2])}}computeVertexNormals(){let e=this.index,t=this.getAttribute("position");if(t!==void 0){let n=this.getAttribute("normal");if(n===void 0)n=new rt(new Float32Array(t.count*3),3),this.setAttribute("normal",n);else for(let h=0,p=n.count;h<p;h++)n.setXYZ(h,0,0,0);let r=new D,a=new D,s=new D,o=new D,l=new D,c=new D,d=new D,u=new D;if(e)for(let h=0,p=e.count;h<p;h+=3){let x=e.getX(h+0),y=e.getX(h+1),f=e.getX(h+2);r.fromBufferAttribute(t,x),a.fromBufferAttribute(t,y),s.fromBufferAttribute(t,f),d.subVectors(s,a),u.subVectors(r,a),d.cross(u),o.fromBufferAttribute(n,x),l.fromBufferAttribute(n,y),c.fromBufferAttribute(n,f),o.add(d),l.add(d),c.add(d),n.setXYZ(x,o.x,o.y,o.z),n.setXYZ(y,l.x,l.y,l.z),n.setXYZ(f,c.x,c.y,c.z)}else for(let h=0,p=t.count;h<p;h+=3)r.fromBufferAttribute(t,h+0),a.fromBufferAttribute(t,h+1),s.fromBufferAttribute(t,h+2),d.subVectors(s,a),u.subVectors(r,a),d.cross(u),n.setXYZ(h+0,d.x,d.y,d.z),n.setXYZ(h+1,d.x,d.y,d.z),n.setXYZ(h+2,d.x,d.y,d.z);this.normalizeNormals(),n.needsUpdate=!0}}normalizeNormals(){let e=this.attributes.normal;for(let t=0,n=e.count;t<n;t++)xt.fromBufferAttribute(e,t),xt.normalize(),e.setXYZ(t,xt.x,xt.y,xt.z)}toNonIndexed(){function e(o,l){let c=o.array,d=o.itemSize,u=o.normalized,h=new c.constructor(l.length*d),p=0,x=0;for(let y=0,f=l.length;y<f;y++){o.isInterleavedBufferAttribute?p=l[y]*o.data.stride+o.offset:p=l[y]*d;for(let m=0;m<d;m++)h[x++]=c[p++]}return new rt(h,d,u)}if(this.index===null)return console.warn("THREE.BufferGeometry.toNonIndexed(): BufferGeometry is already non-indexed."),this;let t=new i,n=this.index.array,r=this.attributes;for(let o in r){let l=r[o],c=e(l,n);t.setAttribute(o,c)}let a=this.morphAttributes;for(let o in a){let l=[],c=a[o];for(let d=0,u=c.length;d<u;d++){let h=c[d],p=e(h,n);l.push(p)}t.morphAttributes[o]=l}t.morphTargetsRelative=this.morphTargetsRelative;let s=this.groups;for(let o=0,l=s.length;o<l;o++){let c=s[o];t.addGroup(c.start,c.count,c.materialIndex)}return t}toJSON(){let e={metadata:{version:4.6,type:"BufferGeometry",generator:"BufferGeometry.toJSON"}};if(e.uuid=this.uuid,e.type=this.type,this.name!==""&&(e.name=this.name),Object.keys(this.userData).length>0&&(e.userData=this.userData),this.parameters!==void 0){let l=this.parameters;for(let c in l)l[c]!==void 0&&(e[c]=l[c]);return e}e.data={attributes:{}};let t=this.index;t!==null&&(e.data.index={type:t.array.constructor.name,array:Array.prototype.slice.call(t.array)});let n=this.attributes;for(let l in n){let c=n[l];e.data.attributes[l]=c.toJSON(e.data)}let r={},a=!1;for(let l in this.morphAttributes){let c=this.morphAttributes[l],d=[];for(let u=0,h=c.length;u<h;u++){let p=c[u];d.push(p.toJSON(e.data))}d.length>0&&(r[l]=d,a=!0)}a&&(e.data.morphAttributes=r,e.data.morphTargetsRelative=this.morphTargetsRelative);let s=this.groups;s.length>0&&(e.data.groups=JSON.parse(JSON.stringify(s)));let o=this.boundingSphere;return o!==null&&(e.data.boundingSphere={center:o.center.toArray(),radius:o.radius}),e}clone(){return new this.constructor().copy(this)}copy(e){this.index=null,this.attributes={},this.morphAttributes={},this.groups=[],this.boundingBox=null,this.boundingSphere=null;let t={};this.name=e.name;let n=e.index;n!==null&&this.setIndex(n.clone(t));let r=e.attributes;for(let c in r){let d=r[c];this.setAttribute(c,d.clone(t))}let a=e.morphAttributes;for(let c in a){let d=[],u=a[c];for(let h=0,p=u.length;h<p;h++)d.push(u[h].clone(t));this.morphAttributes[c]=d}this.morphTargetsRelative=e.morphTargetsRelative;let s=e.groups;for(let c=0,d=s.length;c<d;c++){let u=s[c];this.addGroup(u.start,u.count,u.materialIndex)}let o=e.boundingBox;o!==null&&(this.boundingBox=o.clone());let l=e.boundingSphere;return l!==null&&(this.boundingSphere=l.clone()),this.drawRange.start=e.drawRange.start,this.drawRange.count=e.drawRange.count,this.userData=e.userData,this}dispose(){this.dispatchEvent({type:"dispose"})}},gc=new Ke,Kn=new ai,Xr=new Mn,yc=new D,Ai=new D,Ti=new D,Ri=new D,Fs=new D,$r=new D,Yr=new Ae,jr=new Ae,Kr=new Ae,bc=new D,Sc=new D,Cc=new D,Jr=new D,Zr=new D,tt=class extends Ft{constructor(e=new wt,t=new Gt){super(),this.isMesh=!0,this.type="Mesh",this.geometry=e,this.material=t,this.updateMorphTargets()}copy(e,t){return super.copy(e,t),e.morphTargetInfluences!==void 0&&(this.morphTargetInfluences=e.morphTargetInfluences.slice()),e.morphTargetDictionary!==void 0&&(this.morphTargetDictionary=Object.assign({},e.morphTargetDictionary)),this.material=Array.isArray(e.material)?e.material.slice():e.material,this.geometry=e.geometry,this}updateMorphTargets(){let t=this.geometry.morphAttributes,n=Object.keys(t);if(n.length>0){let r=t[n[0]];if(r!==void 0){this.morphTargetInfluences=[],this.morphTargetDictionary={};for(let a=0,s=r.length;a<s;a++){let o=r[a].name||String(a);this.morphTargetInfluences.push(0),this.morphTargetDictionary[o]=a}}}}getVertexPosition(e,t){let n=this.geometry,r=n.attributes.position,a=n.morphAttributes.position,s=n.morphTargetsRelative;t.fromBufferAttribute(r,e);let o=this.morphTargetInfluences;if(a&&o){$r.set(0,0,0);for(let l=0,c=a.length;l<c;l++){let d=o[l],u=a[l];d!==0&&(Fs.fromBufferAttribute(u,e),s?$r.addScaledVector(Fs,d):$r.addScaledVector(Fs.sub(t),d))}t.add($r)}return t}raycast(e,t){let n=this.geometry,r=this.material,a=this.matrixWorld;r!==void 0&&(n.boundingSphere===null&&n.computeBoundingSphere(),Xr.copy(n.boundingSphere),Xr.applyMatrix4(a),Kn.copy(e.ray).recast(e.near),!(Xr.containsPoint(Kn.origin)===!1&&(Kn.intersectSphere(Xr,yc)===null||Kn.origin.distanceToSquared(yc)>(e.far-e.near)**2))&&(gc.copy(a).invert(),Kn.copy(e.ray).applyMatrix4(gc),!(n.boundingBox!==null&&Kn.intersectsBox(n.boundingBox)===!1)&&this._computeIntersections(e,t,Kn)))}_computeIntersections(e,t,n){let r,a=this.geometry,s=this.material,o=a.index,l=a.attributes.position,c=a.attributes.uv,d=a.attributes.uv1,u=a.attributes.normal,h=a.groups,p=a.drawRange;if(o!==null)if(Array.isArray(s))for(let x=0,y=h.length;x<y;x++){let f=h[x],m=s[f.materialIndex],C=Math.max(f.start,p.start),g=Math.min(o.count,Math.min(f.start+f.count,p.start+p.count));for(let _=C,R=g;_<R;_+=3){let A=o.getX(_),w=o.getX(_+1),I=o.getX(_+2);r=Qr(this,m,e,n,c,d,u,A,w,I),r&&(r.faceIndex=Math.floor(_/3),r.face.materialIndex=f.materialIndex,t.push(r))}}else{let x=Math.max(0,p.start),y=Math.min(o.count,p.start+p.count);for(let f=x,m=y;f<m;f+=3){let C=o.getX(f),g=o.getX(f+1),_=o.getX(f+2);r=Qr(this,s,e,n,c,d,u,C,g,_),r&&(r.faceIndex=Math.floor(f/3),t.push(r))}}else if(l!==void 0)if(Array.isArray(s))for(let x=0,y=h.length;x<y;x++){let f=h[x],m=s[f.materialIndex],C=Math.max(f.start,p.start),g=Math.min(l.count,Math.min(f.start+f.count,p.start+p.count));for(let _=C,R=g;_<R;_+=3){let A=_,w=_+1,I=_+2;r=Qr(this,m,e,n,c,d,u,A,w,I),r&&(r.faceIndex=Math.floor(_/3),r.face.materialIndex=f.materialIndex,t.push(r))}}else{let x=Math.max(0,p.start),y=Math.min(l.count,p.start+p.count);for(let f=x,m=y;f<m;f+=3){let C=f,g=f+1,_=f+2;r=Qr(this,s,e,n,c,d,u,C,g,_),r&&(r.faceIndex=Math.floor(f/3),t.push(r))}}}};function Wp(i,e,t,n,r,a,s,o){let l;if(e.side===Ht?l=n.intersectTriangle(s,a,r,!0,o):l=n.intersectTriangle(r,a,s,e.side===Un,o),l===null)return null;Zr.copy(o),Zr.applyMatrix4(i.matrixWorld);let c=t.ray.origin.distanceTo(Zr);return c<t.near||c>t.far?null:{distance:c,point:Zr.clone(),object:i}}function Qr(i,e,t,n,r,a,s,o,l,c){i.getVertexPosition(o,Ai),i.getVertexPosition(l,Ti),i.getVertexPosition(c,Ri);let d=Wp(i,e,t,n,Ai,Ti,Ri,Jr);if(d){r&&(Yr.fromBufferAttribute(r,o),jr.fromBufferAttribute(r,l),Kr.fromBufferAttribute(r,c),d.uv=Fi.getInterpolation(Jr,Ai,Ti,Ri,Yr,jr,Kr,new Ae)),a&&(Yr.fromBufferAttribute(a,o),jr.fromBufferAttribute(a,l),Kr.fromBufferAttribute(a,c),d.uv1=Fi.getInterpolation(Jr,Ai,Ti,Ri,Yr,jr,Kr,new Ae),d.uv2=d.uv1),s&&(bc.fromBufferAttribute(s,o),Sc.fromBufferAttribute(s,l),Cc.fromBufferAttribute(s,c),d.normal=Fi.getInterpolation(Jr,Ai,Ti,Ri,bc,Sc,Cc,new D),d.normal.dot(n.direction)>0&&d.normal.multiplyScalar(-1));let u={a:o,b:l,c,normal:new D,materialIndex:0};Fi.getNormal(Ai,Ti,Ri,u.normal),d.face=u}return d}var pn=class i extends wt{constructor(e=1,t=1,n=1,r=1,a=1,s=1){super(),this.type="BoxGeometry",this.parameters={width:e,height:t,depth:n,widthSegments:r,heightSegments:a,depthSegments:s};let o=this;r=Math.floor(r),a=Math.floor(a),s=Math.floor(s);let l=[],c=[],d=[],u=[],h=0,p=0;x("z","y","x",-1,-1,n,t,e,s,a,0),x("z","y","x",1,-1,n,t,-e,s,a,1),x("x","z","y",1,1,e,n,t,r,s,2),x("x","z","y",1,-1,e,n,-t,r,s,3),x("x","y","z",1,-1,e,t,n,r,a,4),x("x","y","z",-1,-1,e,t,-n,r,a,5),this.setIndex(l),this.setAttribute("position",new Xt(c,3)),this.setAttribute("normal",new Xt(d,3)),this.setAttribute("uv",new Xt(u,2));function x(y,f,m,C,g,_,R,A,w,I,S){let v=_/w,P=R/I,G=_/2,$=R/2,L=A/2,N=w+1,V=I+1,Y=0,X=0,q=new D;for(let Q=0;Q<V;Q++){let ne=Q*P-$;for(let he=0;he<N;he++){let W=he*v-G;q[y]=W*C,q[f]=ne*g,q[m]=L,c.push(q.x,q.y,q.z),q[y]=0,q[f]=0,q[m]=A>0?1:-1,d.push(q.x,q.y,q.z),u.push(he/w),u.push(1-Q/I),Y+=1}}for(let Q=0;Q<I;Q++)for(let ne=0;ne<w;ne++){let he=h+ne+N*Q,W=h+ne+N*(Q+1),K=h+(ne+1)+N*(Q+1),ue=h+(ne+1)+N*Q;l.push(he,W,ue),l.push(W,K,ue),X+=6}o.addGroup(p,X,S),p+=X,h+=Y}}copy(e){return super.copy(e),this.parameters=Object.assign({},e.parameters),this}static fromJSON(e){return new i(e.width,e.height,e.depth,e.widthSegments,e.heightSegments,e.depthSegments)}};function qi(i){let e={};for(let t in i){e[t]={};for(let n in i[t]){let r=i[t][n];r&&(r.isColor||r.isMatrix3||r.isMatrix4||r.isVector2||r.isVector3||r.isVector4||r.isTexture||r.isQuaternion)?r.isRenderTargetTexture?(console.warn("UniformsUtils: Textures of render targets cannot be cloned via cloneUniforms() or mergeUniforms()."),e[t][n]=null):e[t][n]=r.clone():Array.isArray(r)?e[t][n]=r.slice():e[t][n]=r}}return e}function Dt(i){let e={};for(let t=0;t<i.length;t++){let n=qi(i[t]);for(let r in n)e[r]=n[r]}return e}function qp(i){let e=[];for(let t=0;t<i.length;t++)e.push(i[t].clone());return e}function hd(i){return i.getRenderTarget()===null?i.outputColorSpace:je.workingColorSpace}var Xp={clone:qi,merge:Dt},$p=`void main() {
	gl_Position = projectionMatrix * modelViewMatrix * vec4( position, 1.0 );
}`,Yp=`void main() {
	gl_FragColor = vec4( 1.0, 0.0, 0.0, 1.0 );
}`,ln=class extends Hn{constructor(e){super(),this.isShaderMaterial=!0,this.type="ShaderMaterial",this.defines={},this.uniforms={},this.uniformsGroups=[],this.vertexShader=$p,this.fragmentShader=Yp,this.linewidth=1,this.wireframe=!1,this.wireframeLinewidth=1,this.fog=!1,this.lights=!1,this.clipping=!1,this.forceSinglePass=!0,this.extensions={derivatives:!1,fragDepth:!1,drawBuffers:!1,shaderTextureLOD:!1,clipCullDistance:!1},this.defaultAttributeValues={color:[1,1,1],uv:[0,0],uv1:[0,0]},this.index0AttributeName=void 0,this.uniformsNeedUpdate=!1,this.glslVersion=null,e!==void 0&&this.setValues(e)}copy(e){return super.copy(e),this.fragmentShader=e.fragmentShader,this.vertexShader=e.vertexShader,this.uniforms=qi(e.uniforms),this.uniformsGroups=qp(e.uniformsGroups),this.defines=Object.assign({},e.defines),this.wireframe=e.wireframe,this.wireframeLinewidth=e.wireframeLinewidth,this.fog=e.fog,this.lights=e.lights,this.clipping=e.clipping,this.extensions=Object.assign({},e.extensions),this.glslVersion=e.glslVersion,this}toJSON(e){let t=super.toJSON(e);t.glslVersion=this.glslVersion,t.uniforms={};for(let r in this.uniforms){let s=this.uniforms[r].value;s&&s.isTexture?t.uniforms[r]={type:"t",value:s.toJSON(e).uuid}:s&&s.isColor?t.uniforms[r]={type:"c",value:s.getHex()}:s&&s.isVector2?t.uniforms[r]={type:"v2",value:s.toArray()}:s&&s.isVector3?t.uniforms[r]={type:"v3",value:s.toArray()}:s&&s.isVector4?t.uniforms[r]={type:"v4",value:s.toArray()}:s&&s.isMatrix3?t.uniforms[r]={type:"m3",value:s.toArray()}:s&&s.isMatrix4?t.uniforms[r]={type:"m4",value:s.toArray()}:t.uniforms[r]={value:s}}Object.keys(this.defines).length>0&&(t.defines=this.defines),t.vertexShader=this.vertexShader,t.fragmentShader=this.fragmentShader,t.lights=this.lights,t.clipping=this.clipping;let n={};for(let r in this.extensions)this.extensions[r]===!0&&(n[r]=!0);return Object.keys(n).length>0&&(t.extensions=n),t}},Sa=class extends Ft{constructor(){super(),this.isCamera=!0,this.type="Camera",this.matrixWorldInverse=new Ke,this.projectionMatrix=new Ke,this.projectionMatrixInverse=new Ke,this.coordinateSystem=vn}copy(e,t){return super.copy(e,t),this.matrixWorldInverse.copy(e.matrixWorldInverse),this.projectionMatrix.copy(e.projectionMatrix),this.projectionMatrixInverse.copy(e.projectionMatrixInverse),this.coordinateSystem=e.coordinateSystem,this}getWorldDirection(e){return super.getWorldDirection(e).negate()}updateMatrixWorld(e){super.updateMatrixWorld(e),this.matrixWorldInverse.copy(this.matrixWorld).invert()}updateWorldMatrix(e,t){super.updateWorldMatrix(e,t),this.matrixWorldInverse.copy(this.matrixWorld).invert()}clone(){return new this.constructor().copy(this)}},It=class extends Sa{constructor(e=50,t=1,n=.1,r=2e3){super(),this.isPerspectiveCamera=!0,this.type="PerspectiveCamera",this.fov=e,this.zoom=1,this.near=n,this.far=r,this.focus=10,this.aspect=t,this.view=null,this.filmGauge=35,this.filmOffset=0,this.updateProjectionMatrix()}copy(e,t){return super.copy(e,t),this.fov=e.fov,this.zoom=e.zoom,this.near=e.near,this.far=e.far,this.focus=e.focus,this.aspect=e.aspect,this.view=e.view===null?null:Object.assign({},e.view),this.filmGauge=e.filmGauge,this.filmOffset=e.filmOffset,this}setFocalLength(e){let t=.5*this.getFilmHeight()/e;this.fov=hr*2*Math.atan(t),this.updateProjectionMatrix()}getFocalLength(){let e=Math.tan(or*.5*this.fov);return .5*this.getFilmHeight()/e}getEffectiveFOV(){return hr*2*Math.atan(Math.tan(or*.5*this.fov)/this.zoom)}getFilmWidth(){return this.filmGauge*Math.min(this.aspect,1)}getFilmHeight(){return this.filmGauge/Math.max(this.aspect,1)}setViewOffset(e,t,n,r,a,s){this.aspect=e/t,this.view===null&&(this.view={enabled:!0,fullWidth:1,fullHeight:1,offsetX:0,offsetY:0,width:1,height:1}),this.view.enabled=!0,this.view.fullWidth=e,this.view.fullHeight=t,this.view.offsetX=n,this.view.offsetY=r,this.view.width=a,this.view.height=s,this.updateProjectionMatrix()}clearViewOffset(){this.view!==null&&(this.view.enabled=!1),this.updateProjectionMatrix()}updateProjectionMatrix(){let e=this.near,t=e*Math.tan(or*.5*this.fov)/this.zoom,n=2*t,r=this.aspect*n,a=-.5*r,s=this.view;if(this.view!==null&&this.view.enabled){let l=s.fullWidth,c=s.fullHeight;a+=s.offsetX*r/l,t-=s.offsetY*n/c,r*=s.width/l,n*=s.height/c}let o=this.filmOffset;o!==0&&(a+=e*o/this.getFilmWidth()),this.projectionMatrix.makePerspective(a,a+r,t,t-n,e,this.far,this.coordinateSystem),this.projectionMatrixInverse.copy(this.projectionMatrix).invert()}toJSON(e){let t=super.toJSON(e);return t.object.fov=this.fov,t.object.zoom=this.zoom,t.object.near=this.near,t.object.far=this.far,t.object.focus=this.focus,t.object.aspect=this.aspect,this.view!==null&&(t.object.view=Object.assign({},this.view)),t.object.filmGauge=this.filmGauge,t.object.filmOffset=this.filmOffset,t}},Bi=-90,Li=1,Qs=class extends Ft{constructor(e,t,n){super(),this.type="CubeCamera",this.renderTarget=n,this.coordinateSystem=null,this.activeMipmapLevel=0;let r=new It(Bi,Li,e,t);r.layers=this.layers,this.add(r);let a=new It(Bi,Li,e,t);a.layers=this.layers,this.add(a);let s=new It(Bi,Li,e,t);s.layers=this.layers,this.add(s);let o=new It(Bi,Li,e,t);o.layers=this.layers,this.add(o);let l=new It(Bi,Li,e,t);l.layers=this.layers,this.add(l);let c=new It(Bi,Li,e,t);c.layers=this.layers,this.add(c)}updateCoordinateSystem(){let e=this.coordinateSystem,t=this.children.concat(),[n,r,a,s,o,l]=t;for(let c of t)this.remove(c);if(e===vn)n.up.set(0,1,0),n.lookAt(1,0,0),r.up.set(0,1,0),r.lookAt(-1,0,0),a.up.set(0,0,-1),a.lookAt(0,1,0),s.up.set(0,0,1),s.lookAt(0,-1,0),o.up.set(0,1,0),o.lookAt(0,0,1),l.up.set(0,1,0),l.lookAt(0,0,-1);else if(e===pa)n.up.set(0,-1,0),n.lookAt(-1,0,0),r.up.set(0,-1,0),r.lookAt(1,0,0),a.up.set(0,0,1),a.lookAt(0,1,0),s.up.set(0,0,-1),s.lookAt(0,-1,0),o.up.set(0,-1,0),o.lookAt(0,0,1),l.up.set(0,-1,0),l.lookAt(0,0,-1);else throw new Error("THREE.CubeCamera.updateCoordinateSystem(): Invalid coordinate system: "+e);for(let c of t)this.add(c),c.updateMatrixWorld()}update(e,t){this.parent===null&&this.updateMatrixWorld();let{renderTarget:n,activeMipmapLevel:r}=this;this.coordinateSystem!==e.coordinateSystem&&(this.coordinateSystem=e.coordinateSystem,this.updateCoordinateSystem());let[a,s,o,l,c,d]=this.children,u=e.getRenderTarget(),h=e.getActiveCubeFace(),p=e.getActiveMipmapLevel(),x=e.xr.enabled;e.xr.enabled=!1;let y=n.texture.generateMipmaps;n.texture.generateMipmaps=!1,e.setRenderTarget(n,0,r),e.render(t,a),e.setRenderTarget(n,1,r),e.render(t,s),e.setRenderTarget(n,2,r),e.render(t,o),e.setRenderTarget(n,3,r),e.render(t,l),e.setRenderTarget(n,4,r),e.render(t,c),n.texture.generateMipmaps=y,e.setRenderTarget(n,5,r),e.render(t,d),e.setRenderTarget(u,h,p),e.xr.enabled=x,n.texture.needsPMREMUpdate=!0}},Ca=class extends Pt{constructor(e,t,n,r,a,s,o,l,c,d){e=e!==void 0?e:[],t=t!==void 0?t:Gi,super(e,t,n,r,a,s,o,l,c,d),this.isCubeTexture=!0,this.flipY=!1}get images(){return this.image}set images(e){this.image=e}},eo=class extends on{constructor(e=1,t={}){super(e,e,t),this.isWebGLCubeRenderTarget=!0;let n={width:e,height:e,depth:1},r=[n,n,n,n,n,n];t.encoding!==void 0&&(cr("THREE.WebGLCubeRenderTarget: option.encoding has been replaced by option.colorSpace."),t.colorSpace=t.encoding===ii?St:Kt),this.texture=new Ca(r,t.mapping,t.wrapS,t.wrapT,t.magFilter,t.minFilter,t.format,t.type,t.anisotropy,t.colorSpace),this.texture.isRenderTargetTexture=!0,this.texture.generateMipmaps=t.generateMipmaps!==void 0?t.generateMipmaps:!1,this.texture.minFilter=t.minFilter!==void 0?t.minFilter:gt}fromEquirectangularTexture(e,t){this.texture.type=t.type,this.texture.colorSpace=t.colorSpace,this.texture.generateMipmaps=t.generateMipmaps,this.texture.minFilter=t.minFilter,this.texture.magFilter=t.magFilter;let n={uniforms:{tEquirect:{value:null}},vertexShader:`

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
			`},r=new pn(5,5,5),a=new ln({name:"CubemapFromEquirect",uniforms:qi(n.uniforms),vertexShader:n.vertexShader,fragmentShader:n.fragmentShader,side:Ht,blending:Nn});a.uniforms.tEquirect.value=t;let s=new tt(r,a),o=t.minFilter;return t.minFilter===ri&&(t.minFilter=gt),new Qs(1,10,this).update(e,s),t.minFilter=o,s.geometry.dispose(),s.material.dispose(),this}clear(e,t,n,r){let a=e.getRenderTarget();for(let s=0;s<6;s++)e.setRenderTarget(this,s),e.clear(t,n,r);e.setRenderTarget(a)}},Ns=new D,jp=new D,Kp=new Ue,rn=class{constructor(e=new D(1,0,0),t=0){this.isPlane=!0,this.normal=e,this.constant=t}set(e,t){return this.normal.copy(e),this.constant=t,this}setComponents(e,t,n,r){return this.normal.set(e,t,n),this.constant=r,this}setFromNormalAndCoplanarPoint(e,t){return this.normal.copy(e),this.constant=-t.dot(this.normal),this}setFromCoplanarPoints(e,t,n){let r=Ns.subVectors(n,t).cross(jp.subVectors(e,t)).normalize();return this.setFromNormalAndCoplanarPoint(r,e),this}copy(e){return this.normal.copy(e.normal),this.constant=e.constant,this}normalize(){let e=1/this.normal.length();return this.normal.multiplyScalar(e),this.constant*=e,this}negate(){return this.constant*=-1,this.normal.negate(),this}distanceToPoint(e){return this.normal.dot(e)+this.constant}distanceToSphere(e){return this.distanceToPoint(e.center)-e.radius}projectPoint(e,t){return t.copy(e).addScaledVector(this.normal,-this.distanceToPoint(e))}intersectLine(e,t){let n=e.delta(Ns),r=this.normal.dot(n);if(r===0)return this.distanceToPoint(e.start)===0?t.copy(e.start):null;let a=-(e.start.dot(this.normal)+this.constant)/r;return a<0||a>1?null:t.copy(e.start).addScaledVector(n,a)}intersectsLine(e){let t=this.distanceToPoint(e.start),n=this.distanceToPoint(e.end);return t<0&&n>0||n<0&&t>0}intersectsBox(e){return e.intersectsPlane(this)}intersectsSphere(e){return e.intersectsPlane(this)}coplanarPoint(e){return e.copy(this.normal).multiplyScalar(-this.constant)}applyMatrix4(e,t){let n=t||Kp.getNormalMatrix(e),r=this.coplanarPoint(Ns).applyMatrix4(e),a=this.normal.applyMatrix3(n).normalize();return this.constant=-r.dot(a),this}translate(e){return this.constant-=e.dot(this.normal),this}equals(e){return e.normal.equals(this.normal)&&e.constant===this.constant}clone(){return new this.constructor().copy(this)}},Jn=new Mn,ea=new D,fr=class{constructor(e=new rn,t=new rn,n=new rn,r=new rn,a=new rn,s=new rn){this.planes=[e,t,n,r,a,s]}set(e,t,n,r,a,s){let o=this.planes;return o[0].copy(e),o[1].copy(t),o[2].copy(n),o[3].copy(r),o[4].copy(a),o[5].copy(s),this}copy(e){let t=this.planes;for(let n=0;n<6;n++)t[n].copy(e.planes[n]);return this}setFromProjectionMatrix(e,t=vn){let n=this.planes,r=e.elements,a=r[0],s=r[1],o=r[2],l=r[3],c=r[4],d=r[5],u=r[6],h=r[7],p=r[8],x=r[9],y=r[10],f=r[11],m=r[12],C=r[13],g=r[14],_=r[15];if(n[0].setComponents(l-a,h-c,f-p,_-m).normalize(),n[1].setComponents(l+a,h+c,f+p,_+m).normalize(),n[2].setComponents(l+s,h+d,f+x,_+C).normalize(),n[3].setComponents(l-s,h-d,f-x,_-C).normalize(),n[4].setComponents(l-o,h-u,f-y,_-g).normalize(),t===vn)n[5].setComponents(l+o,h+u,f+y,_+g).normalize();else if(t===pa)n[5].setComponents(o,u,y,g).normalize();else throw new Error("THREE.Frustum.setFromProjectionMatrix(): Invalid coordinate system: "+t);return this}intersectsObject(e){if(e.boundingSphere!==void 0)e.boundingSphere===null&&e.computeBoundingSphere(),Jn.copy(e.boundingSphere).applyMatrix4(e.matrixWorld);else{let t=e.geometry;t.boundingSphere===null&&t.computeBoundingSphere(),Jn.copy(t.boundingSphere).applyMatrix4(e.matrixWorld)}return this.intersectsSphere(Jn)}intersectsSprite(e){return Jn.center.set(0,0,0),Jn.radius=.7071067811865476,Jn.applyMatrix4(e.matrixWorld),this.intersectsSphere(Jn)}intersectsSphere(e){let t=this.planes,n=e.center,r=-e.radius;for(let a=0;a<6;a++)if(t[a].distanceToPoint(n)<r)return!1;return!0}intersectsBox(e){let t=this.planes;for(let n=0;n<6;n++){let r=t[n];if(ea.x=r.normal.x>0?e.max.x:e.min.x,ea.y=r.normal.y>0?e.max.y:e.min.y,ea.z=r.normal.z>0?e.max.z:e.min.z,r.distanceToPoint(ea)<0)return!1}return!0}containsPoint(e){let t=this.planes;for(let n=0;n<6;n++)if(t[n].distanceToPoint(e)<0)return!1;return!0}clone(){return new this.constructor().copy(this)}};function pd(){let i=null,e=!1,t=null,n=null;function r(a,s){t(a,s),n=i.requestAnimationFrame(r)}return{start:function(){e!==!0&&t!==null&&(n=i.requestAnimationFrame(r),e=!0)},stop:function(){i.cancelAnimationFrame(n),e=!1},setAnimationLoop:function(a){t=a},setContext:function(a){i=a}}}function Jp(i,e){let t=e.isWebGL2,n=new WeakMap;function r(c,d){let u=c.array,h=c.usage,p=u.byteLength,x=i.createBuffer();i.bindBuffer(d,x),i.bufferData(d,u,h),c.onUploadCallback();let y;if(u instanceof Float32Array)y=i.FLOAT;else if(u instanceof Uint16Array)if(c.isFloat16BufferAttribute)if(t)y=i.HALF_FLOAT;else throw new Error("THREE.WebGLAttributes: Usage of Float16BufferAttribute requires WebGL2.");else y=i.UNSIGNED_SHORT;else if(u instanceof Int16Array)y=i.SHORT;else if(u instanceof Uint32Array)y=i.UNSIGNED_INT;else if(u instanceof Int32Array)y=i.INT;else if(u instanceof Int8Array)y=i.BYTE;else if(u instanceof Uint8Array)y=i.UNSIGNED_BYTE;else if(u instanceof Uint8ClampedArray)y=i.UNSIGNED_BYTE;else throw new Error("THREE.WebGLAttributes: Unsupported buffer data format: "+u);return{buffer:x,type:y,bytesPerElement:u.BYTES_PER_ELEMENT,version:c.version,size:p}}function a(c,d,u){let h=d.array,p=d._updateRange,x=d.updateRanges;if(i.bindBuffer(u,c),p.count===-1&&x.length===0&&i.bufferSubData(u,0,h),x.length!==0){for(let y=0,f=x.length;y<f;y++){let m=x[y];t?i.bufferSubData(u,m.start*h.BYTES_PER_ELEMENT,h,m.start,m.count):i.bufferSubData(u,m.start*h.BYTES_PER_ELEMENT,h.subarray(m.start,m.start+m.count))}d.clearUpdateRanges()}p.count!==-1&&(t?i.bufferSubData(u,p.offset*h.BYTES_PER_ELEMENT,h,p.offset,p.count):i.bufferSubData(u,p.offset*h.BYTES_PER_ELEMENT,h.subarray(p.offset,p.offset+p.count)),p.count=-1),d.onUploadCallback()}function s(c){return c.isInterleavedBufferAttribute&&(c=c.data),n.get(c)}function o(c){c.isInterleavedBufferAttribute&&(c=c.data);let d=n.get(c);d&&(i.deleteBuffer(d.buffer),n.delete(c))}function l(c,d){if(c.isGLBufferAttribute){let h=n.get(c);(!h||h.version<c.version)&&n.set(c,{buffer:c.buffer,type:c.type,bytesPerElement:c.elementSize,version:c.version});return}c.isInterleavedBufferAttribute&&(c=c.data);let u=n.get(c);if(u===void 0)n.set(c,r(c,d));else if(u.version<c.version){if(u.size!==c.array.byteLength)throw new Error("THREE.WebGLAttributes: The size of the buffer attribute's array buffer does not match the original size. Resizing buffer attributes is not supported.");a(u.buffer,c,d),u.version=c.version}}return{get:s,remove:o,update:l}}var xr=class i extends wt{constructor(e=1,t=1,n=1,r=1){super(),this.type="PlaneGeometry",this.parameters={width:e,height:t,widthSegments:n,heightSegments:r};let a=e/2,s=t/2,o=Math.floor(n),l=Math.floor(r),c=o+1,d=l+1,u=e/o,h=t/l,p=[],x=[],y=[],f=[];for(let m=0;m<d;m++){let C=m*h-s;for(let g=0;g<c;g++){let _=g*u-a;x.push(_,-C,0),y.push(0,0,1),f.push(g/o),f.push(1-m/l)}}for(let m=0;m<l;m++)for(let C=0;C<o;C++){let g=C+c*m,_=C+c*(m+1),R=C+1+c*(m+1),A=C+1+c*m;p.push(g,_,A),p.push(_,R,A)}this.setIndex(p),this.setAttribute("position",new Xt(x,3)),this.setAttribute("normal",new Xt(y,3)),this.setAttribute("uv",new Xt(f,2))}copy(e){return super.copy(e),this.parameters=Object.assign({},e.parameters),this}static fromJSON(e){return new i(e.width,e.height,e.widthSegments,e.heightSegments)}},Zp=`#ifdef USE_ALPHAHASH
	if ( diffuseColor.a < getAlphaHashThreshold( vPosition ) ) discard;
#endif`,Qp=`#ifdef USE_ALPHAHASH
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
#endif`,em=`#ifdef USE_ALPHAMAP
	diffuseColor.a *= texture2D( alphaMap, vAlphaMapUv ).g;
#endif`,tm=`#ifdef USE_ALPHAMAP
	uniform sampler2D alphaMap;
#endif`,nm=`#ifdef USE_ALPHATEST
	if ( diffuseColor.a < alphaTest ) discard;
#endif`,im=`#ifdef USE_ALPHATEST
	uniform float alphaTest;
#endif`,rm=`#ifdef USE_AOMAP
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
#endif`,am=`#ifdef USE_AOMAP
	uniform sampler2D aoMap;
	uniform float aoMapIntensity;
#endif`,sm=`#ifdef USE_BATCHING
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
#endif`,om=`#ifdef USE_BATCHING
	mat4 batchingMatrix = getBatchingMatrix( batchId );
#endif`,lm=`vec3 transformed = vec3( position );
#ifdef USE_ALPHAHASH
	vPosition = vec3( position );
#endif`,cm=`vec3 objectNormal = vec3( normal );
#ifdef USE_TANGENT
	vec3 objectTangent = vec3( tangent.xyz );
#endif`,dm=`float G_BlinnPhong_Implicit( ) {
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
} // validated`,um=`#ifdef USE_IRIDESCENCE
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
#endif`,hm=`#ifdef USE_BUMPMAP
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
#endif`,pm=`#if NUM_CLIPPING_PLANES > 0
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
#endif`,mm=`#if NUM_CLIPPING_PLANES > 0
	varying vec3 vClipPosition;
	uniform vec4 clippingPlanes[ NUM_CLIPPING_PLANES ];
#endif`,fm=`#if NUM_CLIPPING_PLANES > 0
	varying vec3 vClipPosition;
#endif`,xm=`#if NUM_CLIPPING_PLANES > 0
	vClipPosition = - mvPosition.xyz;
#endif`,gm=`#if defined( USE_COLOR_ALPHA )
	diffuseColor *= vColor;
#elif defined( USE_COLOR )
	diffuseColor.rgb *= vColor;
#endif`,ym=`#if defined( USE_COLOR_ALPHA )
	varying vec4 vColor;
#elif defined( USE_COLOR )
	varying vec3 vColor;
#endif`,bm=`#if defined( USE_COLOR_ALPHA )
	varying vec4 vColor;
#elif defined( USE_COLOR ) || defined( USE_INSTANCING_COLOR )
	varying vec3 vColor;
#endif`,Sm=`#if defined( USE_COLOR_ALPHA )
	vColor = vec4( 1.0 );
#elif defined( USE_COLOR ) || defined( USE_INSTANCING_COLOR )
	vColor = vec3( 1.0 );
#endif
#ifdef USE_COLOR
	vColor *= color;
#endif
#ifdef USE_INSTANCING_COLOR
	vColor.xyz *= instanceColor.xyz;
#endif`,Cm=`#define PI 3.141592653589793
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
} // validated`,Em=`#ifdef ENVMAP_TYPE_CUBE_UV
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
#endif`,vm=`vec3 transformedNormal = objectNormal;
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
#endif`,_m=`#ifdef USE_DISPLACEMENTMAP
	uniform sampler2D displacementMap;
	uniform float displacementScale;
	uniform float displacementBias;
#endif`,Mm=`#ifdef USE_DISPLACEMENTMAP
	transformed += normalize( objectNormal ) * ( texture2D( displacementMap, vDisplacementMapUv ).x * displacementScale + displacementBias );
#endif`,wm=`#ifdef USE_EMISSIVEMAP
	vec4 emissiveColor = texture2D( emissiveMap, vEmissiveMapUv );
	totalEmissiveRadiance *= emissiveColor.rgb;
#endif`,Am=`#ifdef USE_EMISSIVEMAP
	uniform sampler2D emissiveMap;
#endif`,Tm="gl_FragColor = linearToOutputTexel( gl_FragColor );",Rm=`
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
}`,Bm=`#ifdef USE_ENVMAP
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
#endif`,Lm=`#ifdef USE_ENVMAP
	uniform float envMapIntensity;
	uniform float flipEnvMap;
	#ifdef ENVMAP_TYPE_CUBE
		uniform samplerCube envMap;
	#else
		uniform sampler2D envMap;
	#endif

#endif`,Dm=`#ifdef USE_ENVMAP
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
#endif`,Im=`#ifdef USE_ENVMAP
	#if defined( USE_BUMPMAP ) || defined( USE_NORMALMAP ) || defined( PHONG ) || defined( LAMBERT )
		#define ENV_WORLDPOS
	#endif
	#ifdef ENV_WORLDPOS

		varying vec3 vWorldPosition;
	#else
		varying vec3 vReflect;
		uniform float refractionRatio;
	#endif
#endif`,Pm=`#ifdef USE_ENVMAP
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
#endif`,Fm=`#ifdef USE_FOG
	vFogDepth = - mvPosition.z;
#endif`,Nm=`#ifdef USE_FOG
	varying float vFogDepth;
#endif`,km=`#ifdef USE_FOG
	#ifdef FOG_EXP2
		float fogFactor = 1.0 - exp( - fogDensity * fogDensity * vFogDepth * vFogDepth );
	#else
		float fogFactor = smoothstep( fogNear, fogFar, vFogDepth );
	#endif
	gl_FragColor.rgb = mix( gl_FragColor.rgb, fogColor, fogFactor );
#endif`,Um=`#ifdef USE_FOG
	uniform vec3 fogColor;
	varying float vFogDepth;
	#ifdef FOG_EXP2
		uniform float fogDensity;
	#else
		uniform float fogNear;
		uniform float fogFar;
	#endif
#endif`,Om=`#ifdef USE_GRADIENTMAP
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
}`,Hm=`#ifdef USE_LIGHTMAP
	vec4 lightMapTexel = texture2D( lightMap, vLightMapUv );
	vec3 lightMapIrradiance = lightMapTexel.rgb * lightMapIntensity;
	reflectedLight.indirectDiffuse += lightMapIrradiance;
#endif`,Gm=`#ifdef USE_LIGHTMAP
	uniform sampler2D lightMap;
	uniform float lightMapIntensity;
#endif`,zm=`LambertMaterial material;
material.diffuseColor = diffuseColor.rgb;
material.specularStrength = specularStrength;`,Vm=`varying vec3 vViewPosition;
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
#define RE_IndirectDiffuse		RE_IndirectDiffuse_Lambert`,Wm=`uniform bool receiveShadow;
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
#endif`,qm=`#ifdef USE_ENVMAP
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
#endif`,Xm=`ToonMaterial material;
material.diffuseColor = diffuseColor.rgb;`,$m=`varying vec3 vViewPosition;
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
#define RE_IndirectDiffuse		RE_IndirectDiffuse_Toon`,Ym=`BlinnPhongMaterial material;
material.diffuseColor = diffuseColor.rgb;
material.specularColor = specular;
material.specularShininess = shininess;
material.specularStrength = specularStrength;`,jm=`varying vec3 vViewPosition;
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
#define RE_IndirectDiffuse		RE_IndirectDiffuse_BlinnPhong`,Km=`PhysicalMaterial material;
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
#endif`,Jm=`struct PhysicalMaterial {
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
}`,Zm=`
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
#endif`,Qm=`#if defined( RE_IndirectDiffuse )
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
#endif`,ef=`#if defined( RE_IndirectDiffuse )
	RE_IndirectDiffuse( irradiance, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight );
#endif
#if defined( RE_IndirectSpecular )
	RE_IndirectSpecular( radiance, iblIrradiance, clearcoatRadiance, geometryPosition, geometryNormal, geometryViewDir, geometryClearcoatNormal, material, reflectedLight );
#endif`,tf=`#if defined( USE_LOGDEPTHBUF ) && defined( USE_LOGDEPTHBUF_EXT )
	gl_FragDepthEXT = vIsPerspective == 0.0 ? gl_FragCoord.z : log2( vFragDepth ) * logDepthBufFC * 0.5;
#endif`,nf=`#if defined( USE_LOGDEPTHBUF ) && defined( USE_LOGDEPTHBUF_EXT )
	uniform float logDepthBufFC;
	varying float vFragDepth;
	varying float vIsPerspective;
#endif`,rf=`#ifdef USE_LOGDEPTHBUF
	#ifdef USE_LOGDEPTHBUF_EXT
		varying float vFragDepth;
		varying float vIsPerspective;
	#else
		uniform float logDepthBufFC;
	#endif
#endif`,af=`#ifdef USE_LOGDEPTHBUF
	#ifdef USE_LOGDEPTHBUF_EXT
		vFragDepth = 1.0 + gl_Position.w;
		vIsPerspective = float( isPerspectiveMatrix( projectionMatrix ) );
	#else
		if ( isPerspectiveMatrix( projectionMatrix ) ) {
			gl_Position.z = log2( max( EPSILON, gl_Position.w + 1.0 ) ) * logDepthBufFC - 1.0;
			gl_Position.z *= gl_Position.w;
		}
	#endif
#endif`,sf=`#ifdef USE_MAP
	vec4 sampledDiffuseColor = texture2D( map, vMapUv );
	#ifdef DECODE_VIDEO_TEXTURE
		sampledDiffuseColor = vec4( mix( pow( sampledDiffuseColor.rgb * 0.9478672986 + vec3( 0.0521327014 ), vec3( 2.4 ) ), sampledDiffuseColor.rgb * 0.0773993808, vec3( lessThanEqual( sampledDiffuseColor.rgb, vec3( 0.04045 ) ) ) ), sampledDiffuseColor.w );

	#endif
	diffuseColor *= sampledDiffuseColor;
#endif`,of=`#ifdef USE_MAP
	uniform sampler2D map;
#endif`,lf=`#if defined( USE_MAP ) || defined( USE_ALPHAMAP )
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
#endif`,cf=`#if defined( USE_POINTS_UV )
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
#endif`,df=`float metalnessFactor = metalness;
#ifdef USE_METALNESSMAP
	vec4 texelMetalness = texture2D( metalnessMap, vMetalnessMapUv );
	metalnessFactor *= texelMetalness.b;
#endif`,uf=`#ifdef USE_METALNESSMAP
	uniform sampler2D metalnessMap;
#endif`,hf=`#if defined( USE_MORPHCOLORS ) && defined( MORPHTARGETS_TEXTURE )
	vColor *= morphTargetBaseInfluence;
	for ( int i = 0; i < MORPHTARGETS_COUNT; i ++ ) {
		#if defined( USE_COLOR_ALPHA )
			if ( morphTargetInfluences[ i ] != 0.0 ) vColor += getMorph( gl_VertexID, i, 2 ) * morphTargetInfluences[ i ];
		#elif defined( USE_COLOR )
			if ( morphTargetInfluences[ i ] != 0.0 ) vColor += getMorph( gl_VertexID, i, 2 ).rgb * morphTargetInfluences[ i ];
		#endif
	}
#endif`,pf=`#ifdef USE_MORPHNORMALS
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
#endif`,mf=`#ifdef USE_MORPHTARGETS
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
#endif`,ff=`#ifdef USE_MORPHTARGETS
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
#endif`,xf=`float faceDirection = gl_FrontFacing ? 1.0 : - 1.0;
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
vec3 nonPerturbedNormal = normal;`,gf=`#ifdef USE_NORMALMAP_OBJECTSPACE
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
#endif`,yf=`#ifndef FLAT_SHADED
	varying vec3 vNormal;
	#ifdef USE_TANGENT
		varying vec3 vTangent;
		varying vec3 vBitangent;
	#endif
#endif`,bf=`#ifndef FLAT_SHADED
	varying vec3 vNormal;
	#ifdef USE_TANGENT
		varying vec3 vTangent;
		varying vec3 vBitangent;
	#endif
#endif`,Sf=`#ifndef FLAT_SHADED
	vNormal = normalize( transformedNormal );
	#ifdef USE_TANGENT
		vTangent = normalize( transformedTangent );
		vBitangent = normalize( cross( vNormal, vTangent ) * tangent.w );
	#endif
#endif`,Cf=`#ifdef USE_NORMALMAP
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
#endif`,Ef=`#ifdef USE_CLEARCOAT
	vec3 clearcoatNormal = nonPerturbedNormal;
#endif`,vf=`#ifdef USE_CLEARCOAT_NORMALMAP
	vec3 clearcoatMapN = texture2D( clearcoatNormalMap, vClearcoatNormalMapUv ).xyz * 2.0 - 1.0;
	clearcoatMapN.xy *= clearcoatNormalScale;
	clearcoatNormal = normalize( tbn2 * clearcoatMapN );
#endif`,_f=`#ifdef USE_CLEARCOATMAP
	uniform sampler2D clearcoatMap;
#endif
#ifdef USE_CLEARCOAT_NORMALMAP
	uniform sampler2D clearcoatNormalMap;
	uniform vec2 clearcoatNormalScale;
#endif
#ifdef USE_CLEARCOAT_ROUGHNESSMAP
	uniform sampler2D clearcoatRoughnessMap;
#endif`,Mf=`#ifdef USE_IRIDESCENCEMAP
	uniform sampler2D iridescenceMap;
#endif
#ifdef USE_IRIDESCENCE_THICKNESSMAP
	uniform sampler2D iridescenceThicknessMap;
#endif`,wf=`#ifdef OPAQUE
diffuseColor.a = 1.0;
#endif
#ifdef USE_TRANSMISSION
diffuseColor.a *= material.transmissionAlpha;
#endif
gl_FragColor = vec4( outgoingLight, diffuseColor.a );`,Af=`vec3 packNormalToRGB( const in vec3 normal ) {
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
}`,Tf=`#ifdef PREMULTIPLIED_ALPHA
	gl_FragColor.rgb *= gl_FragColor.a;
#endif`,Rf=`vec4 mvPosition = vec4( transformed, 1.0 );
#ifdef USE_BATCHING
	mvPosition = batchingMatrix * mvPosition;
#endif
#ifdef USE_INSTANCING
	mvPosition = instanceMatrix * mvPosition;
#endif
mvPosition = modelViewMatrix * mvPosition;
gl_Position = projectionMatrix * mvPosition;`,Bf=`#ifdef DITHERING
	gl_FragColor.rgb = dithering( gl_FragColor.rgb );
#endif`,Lf=`#ifdef DITHERING
	vec3 dithering( vec3 color ) {
		float grid_position = rand( gl_FragCoord.xy );
		vec3 dither_shift_RGB = vec3( 0.25 / 255.0, -0.25 / 255.0, 0.25 / 255.0 );
		dither_shift_RGB = mix( 2.0 * dither_shift_RGB, -2.0 * dither_shift_RGB, grid_position );
		return color + dither_shift_RGB;
	}
#endif`,Df=`float roughnessFactor = roughness;
#ifdef USE_ROUGHNESSMAP
	vec4 texelRoughness = texture2D( roughnessMap, vRoughnessMapUv );
	roughnessFactor *= texelRoughness.g;
#endif`,If=`#ifdef USE_ROUGHNESSMAP
	uniform sampler2D roughnessMap;
#endif`,Pf=`#if NUM_SPOT_LIGHT_COORDS > 0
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
#endif`,Ff=`#if NUM_SPOT_LIGHT_COORDS > 0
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
#endif`,Nf=`#if ( defined( USE_SHADOWMAP ) && ( NUM_DIR_LIGHT_SHADOWS > 0 || NUM_POINT_LIGHT_SHADOWS > 0 ) ) || ( NUM_SPOT_LIGHT_COORDS > 0 )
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
#endif`,kf=`float getShadowMask() {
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
}`,Uf=`#ifdef USE_SKINNING
	mat4 boneMatX = getBoneMatrix( skinIndex.x );
	mat4 boneMatY = getBoneMatrix( skinIndex.y );
	mat4 boneMatZ = getBoneMatrix( skinIndex.z );
	mat4 boneMatW = getBoneMatrix( skinIndex.w );
#endif`,Of=`#ifdef USE_SKINNING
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
#endif`,Hf=`#ifdef USE_SKINNING
	vec4 skinVertex = bindMatrix * vec4( transformed, 1.0 );
	vec4 skinned = vec4( 0.0 );
	skinned += boneMatX * skinVertex * skinWeight.x;
	skinned += boneMatY * skinVertex * skinWeight.y;
	skinned += boneMatZ * skinVertex * skinWeight.z;
	skinned += boneMatW * skinVertex * skinWeight.w;
	transformed = ( bindMatrixInverse * skinned ).xyz;
#endif`,Gf=`#ifdef USE_SKINNING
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
#endif`,zf=`float specularStrength;
#ifdef USE_SPECULARMAP
	vec4 texelSpecular = texture2D( specularMap, vSpecularMapUv );
	specularStrength = texelSpecular.r;
#else
	specularStrength = 1.0;
#endif`,Vf=`#ifdef USE_SPECULARMAP
	uniform sampler2D specularMap;
#endif`,Wf=`#if defined( TONE_MAPPING )
	gl_FragColor.rgb = toneMapping( gl_FragColor.rgb );
#endif`,qf=`#ifndef saturate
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
vec3 CustomToneMapping( vec3 color ) { return color; }`,Xf=`#ifdef USE_TRANSMISSION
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
#endif`,$f=`#ifdef USE_TRANSMISSION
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
#endif`,Yf=`#if defined( USE_UV ) || defined( USE_ANISOTROPY )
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
#endif`,jf=`#if defined( USE_UV ) || defined( USE_ANISOTROPY )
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
#endif`,Kf=`#if defined( USE_UV ) || defined( USE_ANISOTROPY )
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
#endif`,Jf=`#if defined( USE_ENVMAP ) || defined( DISTANCE ) || defined ( USE_SHADOWMAP ) || defined ( USE_TRANSMISSION ) || NUM_SPOT_LIGHT_COORDS > 0
	vec4 worldPosition = vec4( transformed, 1.0 );
	#ifdef USE_BATCHING
		worldPosition = batchingMatrix * worldPosition;
	#endif
	#ifdef USE_INSTANCING
		worldPosition = instanceMatrix * worldPosition;
	#endif
	worldPosition = modelMatrix * worldPosition;
#endif`,Zf=`varying vec2 vUv;
uniform mat3 uvTransform;
void main() {
	vUv = ( uvTransform * vec3( uv, 1 ) ).xy;
	gl_Position = vec4( position.xy, 1.0, 1.0 );
}`,Qf=`uniform sampler2D t2D;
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
}`,ex=`varying vec3 vWorldDirection;
#include <common>
void main() {
	vWorldDirection = transformDirection( position, modelMatrix );
	#include <begin_vertex>
	#include <project_vertex>
	gl_Position.z = gl_Position.w;
}`,tx=`#ifdef ENVMAP_TYPE_CUBE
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
}`,nx=`varying vec3 vWorldDirection;
#include <common>
void main() {
	vWorldDirection = transformDirection( position, modelMatrix );
	#include <begin_vertex>
	#include <project_vertex>
	gl_Position.z = gl_Position.w;
}`,ix=`uniform samplerCube tCube;
uniform float tFlip;
uniform float opacity;
varying vec3 vWorldDirection;
void main() {
	vec4 texColor = textureCube( tCube, vec3( tFlip * vWorldDirection.x, vWorldDirection.yz ) );
	gl_FragColor = texColor;
	gl_FragColor.a *= opacity;
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
}`,rx=`#include <common>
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
}`,ax=`#if DEPTH_PACKING == 3200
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
}`,sx=`#define DISTANCE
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
}`,ox=`#define DISTANCE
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
}`,lx=`varying vec3 vWorldDirection;
#include <common>
void main() {
	vWorldDirection = transformDirection( position, modelMatrix );
	#include <begin_vertex>
	#include <project_vertex>
}`,cx=`uniform sampler2D tEquirect;
varying vec3 vWorldDirection;
#include <common>
void main() {
	vec3 direction = normalize( vWorldDirection );
	vec2 sampleUV = equirectUv( direction );
	gl_FragColor = texture2D( tEquirect, sampleUV );
	#include <tonemapping_fragment>
	#include <colorspace_fragment>
}`,dx=`uniform float scale;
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
}`,ux=`uniform vec3 diffuse;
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
}`,hx=`#include <common>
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
}`,px=`uniform vec3 diffuse;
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
}`,mx=`#define LAMBERT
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
}`,fx=`#define LAMBERT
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
}`,xx=`#define MATCAP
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
}`,gx=`#define MATCAP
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
}`,yx=`#define NORMAL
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
}`,bx=`#define NORMAL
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
}`,Sx=`#define PHONG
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
}`,Cx=`#define PHONG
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
}`,Ex=`#define STANDARD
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
}`,vx=`#define STANDARD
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
}`,_x=`#define TOON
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
}`,Mx=`#define TOON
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
}`,wx=`uniform float size;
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
}`,Ax=`uniform vec3 diffuse;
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
}`,Tx=`#include <common>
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
}`,Rx=`uniform vec3 color;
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
}`,Bx=`uniform float rotation;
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
}`,Lx=`uniform vec3 diffuse;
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
}`,ke={alphahash_fragment:Zp,alphahash_pars_fragment:Qp,alphamap_fragment:em,alphamap_pars_fragment:tm,alphatest_fragment:nm,alphatest_pars_fragment:im,aomap_fragment:rm,aomap_pars_fragment:am,batching_pars_vertex:sm,batching_vertex:om,begin_vertex:lm,beginnormal_vertex:cm,bsdfs:dm,iridescence_fragment:um,bumpmap_pars_fragment:hm,clipping_planes_fragment:pm,clipping_planes_pars_fragment:mm,clipping_planes_pars_vertex:fm,clipping_planes_vertex:xm,color_fragment:gm,color_pars_fragment:ym,color_pars_vertex:bm,color_vertex:Sm,common:Cm,cube_uv_reflection_fragment:Em,defaultnormal_vertex:vm,displacementmap_pars_vertex:_m,displacementmap_vertex:Mm,emissivemap_fragment:wm,emissivemap_pars_fragment:Am,colorspace_fragment:Tm,colorspace_pars_fragment:Rm,envmap_fragment:Bm,envmap_common_pars_fragment:Lm,envmap_pars_fragment:Dm,envmap_pars_vertex:Im,envmap_physical_pars_fragment:qm,envmap_vertex:Pm,fog_vertex:Fm,fog_pars_vertex:Nm,fog_fragment:km,fog_pars_fragment:Um,gradientmap_pars_fragment:Om,lightmap_fragment:Hm,lightmap_pars_fragment:Gm,lights_lambert_fragment:zm,lights_lambert_pars_fragment:Vm,lights_pars_begin:Wm,lights_toon_fragment:Xm,lights_toon_pars_fragment:$m,lights_phong_fragment:Ym,lights_phong_pars_fragment:jm,lights_physical_fragment:Km,lights_physical_pars_fragment:Jm,lights_fragment_begin:Zm,lights_fragment_maps:Qm,lights_fragment_end:ef,logdepthbuf_fragment:tf,logdepthbuf_pars_fragment:nf,logdepthbuf_pars_vertex:rf,logdepthbuf_vertex:af,map_fragment:sf,map_pars_fragment:of,map_particle_fragment:lf,map_particle_pars_fragment:cf,metalnessmap_fragment:df,metalnessmap_pars_fragment:uf,morphcolor_vertex:hf,morphnormal_vertex:pf,morphtarget_pars_vertex:mf,morphtarget_vertex:ff,normal_fragment_begin:xf,normal_fragment_maps:gf,normal_pars_fragment:yf,normal_pars_vertex:bf,normal_vertex:Sf,normalmap_pars_fragment:Cf,clearcoat_normal_fragment_begin:Ef,clearcoat_normal_fragment_maps:vf,clearcoat_pars_fragment:_f,iridescence_pars_fragment:Mf,opaque_fragment:wf,packing:Af,premultiplied_alpha_fragment:Tf,project_vertex:Rf,dithering_fragment:Bf,dithering_pars_fragment:Lf,roughnessmap_fragment:Df,roughnessmap_pars_fragment:If,shadowmap_pars_fragment:Pf,shadowmap_pars_vertex:Ff,shadowmap_vertex:Nf,shadowmask_pars_fragment:kf,skinbase_vertex:Uf,skinning_pars_vertex:Of,skinning_vertex:Hf,skinnormal_vertex:Gf,specularmap_fragment:zf,specularmap_pars_fragment:Vf,tonemapping_fragment:Wf,tonemapping_pars_fragment:qf,transmission_fragment:Xf,transmission_pars_fragment:$f,uv_pars_fragment:Yf,uv_pars_vertex:jf,uv_vertex:Kf,worldpos_vertex:Jf,background_vert:Zf,background_frag:Qf,backgroundCube_vert:ex,backgroundCube_frag:tx,cube_vert:nx,cube_frag:ix,depth_vert:rx,depth_frag:ax,distanceRGBA_vert:sx,distanceRGBA_frag:ox,equirect_vert:lx,equirect_frag:cx,linedashed_vert:dx,linedashed_frag:ux,meshbasic_vert:hx,meshbasic_frag:px,meshlambert_vert:mx,meshlambert_frag:fx,meshmatcap_vert:xx,meshmatcap_frag:gx,meshnormal_vert:yx,meshnormal_frag:bx,meshphong_vert:Sx,meshphong_frag:Cx,meshphysical_vert:Ex,meshphysical_frag:vx,meshtoon_vert:_x,meshtoon_frag:Mx,points_vert:wx,points_frag:Ax,shadow_vert:Tx,shadow_frag:Rx,sprite_vert:Bx,sprite_frag:Lx},ce={common:{diffuse:{value:new Ge(16777215)},opacity:{value:1},map:{value:null},mapTransform:{value:new Ue},alphaMap:{value:null},alphaMapTransform:{value:new Ue},alphaTest:{value:0}},specularmap:{specularMap:{value:null},specularMapTransform:{value:new Ue}},envmap:{envMap:{value:null},flipEnvMap:{value:-1},reflectivity:{value:1},ior:{value:1.5},refractionRatio:{value:.98}},aomap:{aoMap:{value:null},aoMapIntensity:{value:1},aoMapTransform:{value:new Ue}},lightmap:{lightMap:{value:null},lightMapIntensity:{value:1},lightMapTransform:{value:new Ue}},bumpmap:{bumpMap:{value:null},bumpMapTransform:{value:new Ue},bumpScale:{value:1}},normalmap:{normalMap:{value:null},normalMapTransform:{value:new Ue},normalScale:{value:new Ae(1,1)}},displacementmap:{displacementMap:{value:null},displacementMapTransform:{value:new Ue},displacementScale:{value:1},displacementBias:{value:0}},emissivemap:{emissiveMap:{value:null},emissiveMapTransform:{value:new Ue}},metalnessmap:{metalnessMap:{value:null},metalnessMapTransform:{value:new Ue}},roughnessmap:{roughnessMap:{value:null},roughnessMapTransform:{value:new Ue}},gradientmap:{gradientMap:{value:null}},fog:{fogDensity:{value:25e-5},fogNear:{value:1},fogFar:{value:2e3},fogColor:{value:new Ge(16777215)}},lights:{ambientLightColor:{value:[]},lightProbe:{value:[]},directionalLights:{value:[],properties:{direction:{},color:{}}},directionalLightShadows:{value:[],properties:{shadowBias:{},shadowNormalBias:{},shadowRadius:{},shadowMapSize:{}}},directionalShadowMap:{value:[]},directionalShadowMatrix:{value:[]},spotLights:{value:[],properties:{color:{},position:{},direction:{},distance:{},coneCos:{},penumbraCos:{},decay:{}}},spotLightShadows:{value:[],properties:{shadowBias:{},shadowNormalBias:{},shadowRadius:{},shadowMapSize:{}}},spotLightMap:{value:[]},spotShadowMap:{value:[]},spotLightMatrix:{value:[]},pointLights:{value:[],properties:{color:{},position:{},decay:{},distance:{}}},pointLightShadows:{value:[],properties:{shadowBias:{},shadowNormalBias:{},shadowRadius:{},shadowMapSize:{},shadowCameraNear:{},shadowCameraFar:{}}},pointShadowMap:{value:[]},pointShadowMatrix:{value:[]},hemisphereLights:{value:[],properties:{direction:{},skyColor:{},groundColor:{}}},rectAreaLights:{value:[],properties:{color:{},position:{},width:{},height:{}}},ltc_1:{value:null},ltc_2:{value:null}},points:{diffuse:{value:new Ge(16777215)},opacity:{value:1},size:{value:1},scale:{value:1},map:{value:null},alphaMap:{value:null},alphaMapTransform:{value:new Ue},alphaTest:{value:0},uvTransform:{value:new Ue}},sprite:{diffuse:{value:new Ge(16777215)},opacity:{value:1},center:{value:new Ae(.5,.5)},rotation:{value:0},map:{value:null},mapTransform:{value:new Ue},alphaMap:{value:null},alphaMapTransform:{value:new Ue},alphaTest:{value:0}}},un={basic:{uniforms:Dt([ce.common,ce.specularmap,ce.envmap,ce.aomap,ce.lightmap,ce.fog]),vertexShader:ke.meshbasic_vert,fragmentShader:ke.meshbasic_frag},lambert:{uniforms:Dt([ce.common,ce.specularmap,ce.envmap,ce.aomap,ce.lightmap,ce.emissivemap,ce.bumpmap,ce.normalmap,ce.displacementmap,ce.fog,ce.lights,{emissive:{value:new Ge(0)}}]),vertexShader:ke.meshlambert_vert,fragmentShader:ke.meshlambert_frag},phong:{uniforms:Dt([ce.common,ce.specularmap,ce.envmap,ce.aomap,ce.lightmap,ce.emissivemap,ce.bumpmap,ce.normalmap,ce.displacementmap,ce.fog,ce.lights,{emissive:{value:new Ge(0)},specular:{value:new Ge(1118481)},shininess:{value:30}}]),vertexShader:ke.meshphong_vert,fragmentShader:ke.meshphong_frag},standard:{uniforms:Dt([ce.common,ce.envmap,ce.aomap,ce.lightmap,ce.emissivemap,ce.bumpmap,ce.normalmap,ce.displacementmap,ce.roughnessmap,ce.metalnessmap,ce.fog,ce.lights,{emissive:{value:new Ge(0)},roughness:{value:1},metalness:{value:0},envMapIntensity:{value:1}}]),vertexShader:ke.meshphysical_vert,fragmentShader:ke.meshphysical_frag},toon:{uniforms:Dt([ce.common,ce.aomap,ce.lightmap,ce.emissivemap,ce.bumpmap,ce.normalmap,ce.displacementmap,ce.gradientmap,ce.fog,ce.lights,{emissive:{value:new Ge(0)}}]),vertexShader:ke.meshtoon_vert,fragmentShader:ke.meshtoon_frag},matcap:{uniforms:Dt([ce.common,ce.bumpmap,ce.normalmap,ce.displacementmap,ce.fog,{matcap:{value:null}}]),vertexShader:ke.meshmatcap_vert,fragmentShader:ke.meshmatcap_frag},points:{uniforms:Dt([ce.points,ce.fog]),vertexShader:ke.points_vert,fragmentShader:ke.points_frag},dashed:{uniforms:Dt([ce.common,ce.fog,{scale:{value:1},dashSize:{value:1},totalSize:{value:2}}]),vertexShader:ke.linedashed_vert,fragmentShader:ke.linedashed_frag},depth:{uniforms:Dt([ce.common,ce.displacementmap]),vertexShader:ke.depth_vert,fragmentShader:ke.depth_frag},normal:{uniforms:Dt([ce.common,ce.bumpmap,ce.normalmap,ce.displacementmap,{opacity:{value:1}}]),vertexShader:ke.meshnormal_vert,fragmentShader:ke.meshnormal_frag},sprite:{uniforms:Dt([ce.sprite,ce.fog]),vertexShader:ke.sprite_vert,fragmentShader:ke.sprite_frag},background:{uniforms:{uvTransform:{value:new Ue},t2D:{value:null},backgroundIntensity:{value:1}},vertexShader:ke.background_vert,fragmentShader:ke.background_frag},backgroundCube:{uniforms:{envMap:{value:null},flipEnvMap:{value:-1},backgroundBlurriness:{value:0},backgroundIntensity:{value:1}},vertexShader:ke.backgroundCube_vert,fragmentShader:ke.backgroundCube_frag},cube:{uniforms:{tCube:{value:null},tFlip:{value:-1},opacity:{value:1}},vertexShader:ke.cube_vert,fragmentShader:ke.cube_frag},equirect:{uniforms:{tEquirect:{value:null}},vertexShader:ke.equirect_vert,fragmentShader:ke.equirect_frag},distanceRGBA:{uniforms:Dt([ce.common,ce.displacementmap,{referencePosition:{value:new D},nearDistance:{value:1},farDistance:{value:1e3}}]),vertexShader:ke.distanceRGBA_vert,fragmentShader:ke.distanceRGBA_frag},shadow:{uniforms:Dt([ce.lights,ce.fog,{color:{value:new Ge(0)},opacity:{value:1}}]),vertexShader:ke.shadow_vert,fragmentShader:ke.shadow_frag}};un.physical={uniforms:Dt([un.standard.uniforms,{clearcoat:{value:0},clearcoatMap:{value:null},clearcoatMapTransform:{value:new Ue},clearcoatNormalMap:{value:null},clearcoatNormalMapTransform:{value:new Ue},clearcoatNormalScale:{value:new Ae(1,1)},clearcoatRoughness:{value:0},clearcoatRoughnessMap:{value:null},clearcoatRoughnessMapTransform:{value:new Ue},iridescence:{value:0},iridescenceMap:{value:null},iridescenceMapTransform:{value:new Ue},iridescenceIOR:{value:1.3},iridescenceThicknessMinimum:{value:100},iridescenceThicknessMaximum:{value:400},iridescenceThicknessMap:{value:null},iridescenceThicknessMapTransform:{value:new Ue},sheen:{value:0},sheenColor:{value:new Ge(0)},sheenColorMap:{value:null},sheenColorMapTransform:{value:new Ue},sheenRoughness:{value:1},sheenRoughnessMap:{value:null},sheenRoughnessMapTransform:{value:new Ue},transmission:{value:0},transmissionMap:{value:null},transmissionMapTransform:{value:new Ue},transmissionSamplerSize:{value:new Ae},transmissionSamplerMap:{value:null},thickness:{value:0},thicknessMap:{value:null},thicknessMapTransform:{value:new Ue},attenuationDistance:{value:0},attenuationColor:{value:new Ge(0)},specularColor:{value:new Ge(1,1,1)},specularColorMap:{value:null},specularColorMapTransform:{value:new Ue},specularIntensity:{value:1},specularIntensityMap:{value:null},specularIntensityMapTransform:{value:new Ue},anisotropyVector:{value:new Ae},anisotropyMap:{value:null},anisotropyMapTransform:{value:new Ue}}]),vertexShader:ke.meshphysical_vert,fragmentShader:ke.meshphysical_frag};var ta={r:0,b:0,g:0};function Dx(i,e,t,n,r,a,s){let o=new Ge(0),l=a===!0?0:1,c,d,u=null,h=0,p=null;function x(f,m){let C=!1,g=m.isScene===!0?m.background:null;g&&g.isTexture&&(g=(m.backgroundBlurriness>0?t:e).get(g)),g===null?y(o,l):g&&g.isColor&&(y(g,1),C=!0);let _=i.xr.getEnvironmentBlendMode();_==="additive"?n.buffers.color.setClear(0,0,0,1,s):_==="alpha-blend"&&n.buffers.color.setClear(0,0,0,0,s),(i.autoClear||C)&&i.clear(i.autoClearColor,i.autoClearDepth,i.autoClearStencil),g&&(g.isCubeTexture||g.mapping===Fa)?(d===void 0&&(d=new tt(new pn(1,1,1),new ln({name:"BackgroundCubeMaterial",uniforms:qi(un.backgroundCube.uniforms),vertexShader:un.backgroundCube.vertexShader,fragmentShader:un.backgroundCube.fragmentShader,side:Ht,depthTest:!1,depthWrite:!1,fog:!1})),d.geometry.deleteAttribute("normal"),d.geometry.deleteAttribute("uv"),d.onBeforeRender=function(R,A,w){this.matrixWorld.copyPosition(w.matrixWorld)},Object.defineProperty(d.material,"envMap",{get:function(){return this.uniforms.envMap.value}}),r.update(d)),d.material.uniforms.envMap.value=g,d.material.uniforms.flipEnvMap.value=g.isCubeTexture&&g.isRenderTargetTexture===!1?-1:1,d.material.uniforms.backgroundBlurriness.value=m.backgroundBlurriness,d.material.uniforms.backgroundIntensity.value=m.backgroundIntensity,d.material.toneMapped=je.getTransfer(g.colorSpace)!==et,(u!==g||h!==g.version||p!==i.toneMapping)&&(d.material.needsUpdate=!0,u=g,h=g.version,p=i.toneMapping),d.layers.enableAll(),f.unshift(d,d.geometry,d.material,0,0,null)):g&&g.isTexture&&(c===void 0&&(c=new tt(new xr(2,2),new ln({name:"BackgroundMaterial",uniforms:qi(un.background.uniforms),vertexShader:un.background.vertexShader,fragmentShader:un.background.fragmentShader,side:Un,depthTest:!1,depthWrite:!1,fog:!1})),c.geometry.deleteAttribute("normal"),Object.defineProperty(c.material,"map",{get:function(){return this.uniforms.t2D.value}}),r.update(c)),c.material.uniforms.t2D.value=g,c.material.uniforms.backgroundIntensity.value=m.backgroundIntensity,c.material.toneMapped=je.getTransfer(g.colorSpace)!==et,g.matrixAutoUpdate===!0&&g.updateMatrix(),c.material.uniforms.uvTransform.value.copy(g.matrix),(u!==g||h!==g.version||p!==i.toneMapping)&&(c.material.needsUpdate=!0,u=g,h=g.version,p=i.toneMapping),c.layers.enableAll(),f.unshift(c,c.geometry,c.material,0,0,null))}function y(f,m){f.getRGB(ta,hd(i)),n.buffers.color.setClear(ta.r,ta.g,ta.b,m,s)}return{getClearColor:function(){return o},setClearColor:function(f,m=1){o.set(f),l=m,y(o,l)},getClearAlpha:function(){return l},setClearAlpha:function(f){l=f,y(o,l)},render:x}}function Ix(i,e,t,n){let r=i.getParameter(i.MAX_VERTEX_ATTRIBS),a=n.isWebGL2?null:e.get("OES_vertex_array_object"),s=n.isWebGL2||a!==null,o={},l=f(null),c=l,d=!1;function u(L,N,V,Y,X){let q=!1;if(s){let Q=y(Y,V,N);c!==Q&&(c=Q,p(c.object)),q=m(L,Y,V,X),q&&C(L,Y,V,X)}else{let Q=N.wireframe===!0;(c.geometry!==Y.id||c.program!==V.id||c.wireframe!==Q)&&(c.geometry=Y.id,c.program=V.id,c.wireframe=Q,q=!0)}X!==null&&t.update(X,i.ELEMENT_ARRAY_BUFFER),(q||d)&&(d=!1,I(L,N,V,Y),X!==null&&i.bindBuffer(i.ELEMENT_ARRAY_BUFFER,t.get(X).buffer))}function h(){return n.isWebGL2?i.createVertexArray():a.createVertexArrayOES()}function p(L){return n.isWebGL2?i.bindVertexArray(L):a.bindVertexArrayOES(L)}function x(L){return n.isWebGL2?i.deleteVertexArray(L):a.deleteVertexArrayOES(L)}function y(L,N,V){let Y=V.wireframe===!0,X=o[L.id];X===void 0&&(X={},o[L.id]=X);let q=X[N.id];q===void 0&&(q={},X[N.id]=q);let Q=q[Y];return Q===void 0&&(Q=f(h()),q[Y]=Q),Q}function f(L){let N=[],V=[],Y=[];for(let X=0;X<r;X++)N[X]=0,V[X]=0,Y[X]=0;return{geometry:null,program:null,wireframe:!1,newAttributes:N,enabledAttributes:V,attributeDivisors:Y,object:L,attributes:{},index:null}}function m(L,N,V,Y){let X=c.attributes,q=N.attributes,Q=0,ne=V.getAttributes();for(let he in ne)if(ne[he].location>=0){let K=X[he],ue=q[he];if(ue===void 0&&(he==="instanceMatrix"&&L.instanceMatrix&&(ue=L.instanceMatrix),he==="instanceColor"&&L.instanceColor&&(ue=L.instanceColor)),K===void 0||K.attribute!==ue||ue&&K.data!==ue.data)return!0;Q++}return c.attributesNum!==Q||c.index!==Y}function C(L,N,V,Y){let X={},q=N.attributes,Q=0,ne=V.getAttributes();for(let he in ne)if(ne[he].location>=0){let K=q[he];K===void 0&&(he==="instanceMatrix"&&L.instanceMatrix&&(K=L.instanceMatrix),he==="instanceColor"&&L.instanceColor&&(K=L.instanceColor));let ue={};ue.attribute=K,K&&K.data&&(ue.data=K.data),X[he]=ue,Q++}c.attributes=X,c.attributesNum=Q,c.index=Y}function g(){let L=c.newAttributes;for(let N=0,V=L.length;N<V;N++)L[N]=0}function _(L){R(L,0)}function R(L,N){let V=c.newAttributes,Y=c.enabledAttributes,X=c.attributeDivisors;V[L]=1,Y[L]===0&&(i.enableVertexAttribArray(L),Y[L]=1),X[L]!==N&&((n.isWebGL2?i:e.get("ANGLE_instanced_arrays"))[n.isWebGL2?"vertexAttribDivisor":"vertexAttribDivisorANGLE"](L,N),X[L]=N)}function A(){let L=c.newAttributes,N=c.enabledAttributes;for(let V=0,Y=N.length;V<Y;V++)N[V]!==L[V]&&(i.disableVertexAttribArray(V),N[V]=0)}function w(L,N,V,Y,X,q,Q){Q===!0?i.vertexAttribIPointer(L,N,V,X,q):i.vertexAttribPointer(L,N,V,Y,X,q)}function I(L,N,V,Y){if(n.isWebGL2===!1&&(L.isInstancedMesh||Y.isInstancedBufferGeometry)&&e.get("ANGLE_instanced_arrays")===null)return;g();let X=Y.attributes,q=V.getAttributes(),Q=N.defaultAttributeValues;for(let ne in q){let he=q[ne];if(he.location>=0){let W=X[ne];if(W===void 0&&(ne==="instanceMatrix"&&L.instanceMatrix&&(W=L.instanceMatrix),ne==="instanceColor"&&L.instanceColor&&(W=L.instanceColor)),W!==void 0){let K=W.normalized,ue=W.itemSize,be=t.get(W);if(be===void 0)continue;let ge=be.buffer,Le=be.type,De=be.bytesPerElement,_e=n.isWebGL2===!0&&(Le===i.INT||Le===i.UNSIGNED_INT||W.gpuType===Qc);if(W.isInterleavedBufferAttribute){let We=W.data,k=We.stride,pt=W.offset;if(We.isInstancedInterleavedBuffer){for(let Ee=0;Ee<he.locationSize;Ee++)R(he.location+Ee,We.meshPerAttribute);L.isInstancedMesh!==!0&&Y._maxInstanceCount===void 0&&(Y._maxInstanceCount=We.meshPerAttribute*We.count)}else for(let Ee=0;Ee<he.locationSize;Ee++)_(he.location+Ee);i.bindBuffer(i.ARRAY_BUFFER,ge);for(let Ee=0;Ee<he.locationSize;Ee++)w(he.location+Ee,ue/he.locationSize,Le,K,k*De,(pt+ue/he.locationSize*Ee)*De,_e)}else{if(W.isInstancedBufferAttribute){for(let We=0;We<he.locationSize;We++)R(he.location+We,W.meshPerAttribute);L.isInstancedMesh!==!0&&Y._maxInstanceCount===void 0&&(Y._maxInstanceCount=W.meshPerAttribute*W.count)}else for(let We=0;We<he.locationSize;We++)_(he.location+We);i.bindBuffer(i.ARRAY_BUFFER,ge);for(let We=0;We<he.locationSize;We++)w(he.location+We,ue/he.locationSize,Le,K,ue*De,ue/he.locationSize*We*De,_e)}}else if(Q!==void 0){let K=Q[ne];if(K!==void 0)switch(K.length){case 2:i.vertexAttrib2fv(he.location,K);break;case 3:i.vertexAttrib3fv(he.location,K);break;case 4:i.vertexAttrib4fv(he.location,K);break;default:i.vertexAttrib1fv(he.location,K)}}}}A()}function S(){G();for(let L in o){let N=o[L];for(let V in N){let Y=N[V];for(let X in Y)x(Y[X].object),delete Y[X];delete N[V]}delete o[L]}}function v(L){if(o[L.id]===void 0)return;let N=o[L.id];for(let V in N){let Y=N[V];for(let X in Y)x(Y[X].object),delete Y[X];delete N[V]}delete o[L.id]}function P(L){for(let N in o){let V=o[N];if(V[L.id]===void 0)continue;let Y=V[L.id];for(let X in Y)x(Y[X].object),delete Y[X];delete V[L.id]}}function G(){$(),d=!0,c!==l&&(c=l,p(c.object))}function $(){l.geometry=null,l.program=null,l.wireframe=!1}return{setup:u,reset:G,resetDefaultState:$,dispose:S,releaseStatesOfGeometry:v,releaseStatesOfProgram:P,initAttributes:g,enableAttribute:_,disableUnusedAttributes:A}}function Px(i,e,t,n){let r=n.isWebGL2,a;function s(d){a=d}function o(d,u){i.drawArrays(a,d,u),t.update(u,a,1)}function l(d,u,h){if(h===0)return;let p,x;if(r)p=i,x="drawArraysInstanced";else if(p=e.get("ANGLE_instanced_arrays"),x="drawArraysInstancedANGLE",p===null){console.error("THREE.WebGLBufferRenderer: using THREE.InstancedBufferGeometry but hardware does not support extension ANGLE_instanced_arrays.");return}p[x](a,d,u,h),t.update(u,a,h)}function c(d,u,h){if(h===0)return;let p=e.get("WEBGL_multi_draw");if(p===null)for(let x=0;x<h;x++)this.render(d[x],u[x]);else{p.multiDrawArraysWEBGL(a,d,0,u,0,h);let x=0;for(let y=0;y<h;y++)x+=u[y];t.update(x,a,1)}}this.setMode=s,this.render=o,this.renderInstances=l,this.renderMultiDraw=c}function Fx(i,e,t){let n;function r(){if(n!==void 0)return n;if(e.has("EXT_texture_filter_anisotropic")===!0){let w=e.get("EXT_texture_filter_anisotropic");n=i.getParameter(w.MAX_TEXTURE_MAX_ANISOTROPY_EXT)}else n=0;return n}function a(w){if(w==="highp"){if(i.getShaderPrecisionFormat(i.VERTEX_SHADER,i.HIGH_FLOAT).precision>0&&i.getShaderPrecisionFormat(i.FRAGMENT_SHADER,i.HIGH_FLOAT).precision>0)return"highp";w="mediump"}return w==="mediump"&&i.getShaderPrecisionFormat(i.VERTEX_SHADER,i.MEDIUM_FLOAT).precision>0&&i.getShaderPrecisionFormat(i.FRAGMENT_SHADER,i.MEDIUM_FLOAT).precision>0?"mediump":"lowp"}let s=typeof WebGL2RenderingContext<"u"&&i.constructor.name==="WebGL2RenderingContext",o=t.precision!==void 0?t.precision:"highp",l=a(o);l!==o&&(console.warn("THREE.WebGLRenderer:",o,"not supported, using",l,"instead."),o=l);let c=s||e.has("WEBGL_draw_buffers"),d=t.logarithmicDepthBuffer===!0,u=i.getParameter(i.MAX_TEXTURE_IMAGE_UNITS),h=i.getParameter(i.MAX_VERTEX_TEXTURE_IMAGE_UNITS),p=i.getParameter(i.MAX_TEXTURE_SIZE),x=i.getParameter(i.MAX_CUBE_MAP_TEXTURE_SIZE),y=i.getParameter(i.MAX_VERTEX_ATTRIBS),f=i.getParameter(i.MAX_VERTEX_UNIFORM_VECTORS),m=i.getParameter(i.MAX_VARYING_VECTORS),C=i.getParameter(i.MAX_FRAGMENT_UNIFORM_VECTORS),g=h>0,_=s||e.has("OES_texture_float"),R=g&&_,A=s?i.getParameter(i.MAX_SAMPLES):0;return{isWebGL2:s,drawBuffers:c,getMaxAnisotropy:r,getMaxPrecision:a,precision:o,logarithmicDepthBuffer:d,maxTextures:u,maxVertexTextures:h,maxTextureSize:p,maxCubemapSize:x,maxAttributes:y,maxVertexUniforms:f,maxVaryings:m,maxFragmentUniforms:C,vertexTextures:g,floatFragmentTextures:_,floatVertexTextures:R,maxSamples:A}}function Nx(i){let e=this,t=null,n=0,r=!1,a=!1,s=new rn,o=new Ue,l={value:null,needsUpdate:!1};this.uniform=l,this.numPlanes=0,this.numIntersection=0,this.init=function(u,h){let p=u.length!==0||h||n!==0||r;return r=h,n=u.length,p},this.beginShadows=function(){a=!0,d(null)},this.endShadows=function(){a=!1},this.setGlobalState=function(u,h){t=d(u,h,0)},this.setState=function(u,h,p){let x=u.clippingPlanes,y=u.clipIntersection,f=u.clipShadows,m=i.get(u);if(!r||x===null||x.length===0||a&&!f)a?d(null):c();else{let C=a?0:n,g=C*4,_=m.clippingState||null;l.value=_,_=d(x,h,g,p);for(let R=0;R!==g;++R)_[R]=t[R];m.clippingState=_,this.numIntersection=y?this.numPlanes:0,this.numPlanes+=C}};function c(){l.value!==t&&(l.value=t,l.needsUpdate=n>0),e.numPlanes=n,e.numIntersection=0}function d(u,h,p,x){let y=u!==null?u.length:0,f=null;if(y!==0){if(f=l.value,x!==!0||f===null){let m=p+y*4,C=h.matrixWorldInverse;o.getNormalMatrix(C),(f===null||f.length<m)&&(f=new Float32Array(m));for(let g=0,_=p;g!==y;++g,_+=4)s.copy(u[g]).applyMatrix4(C,o),s.normal.toArray(f,_),f[_+3]=s.constant}l.value=f,l.needsUpdate=!0}return e.numPlanes=y,e.numIntersection=0,f}}function kx(i){let e=new WeakMap;function t(s,o){return o===Xs?s.mapping=Gi:o===$s&&(s.mapping=zi),s}function n(s){if(s&&s.isTexture){let o=s.mapping;if(o===Xs||o===$s)if(e.has(s)){let l=e.get(s).texture;return t(l,s.mapping)}else{let l=s.image;if(l&&l.height>0){let c=new eo(l.height/2);return c.fromEquirectangularTexture(i,s),e.set(s,c),s.addEventListener("dispose",r),t(c.texture,s.mapping)}else return null}}return s}function r(s){let o=s.target;o.removeEventListener("dispose",r);let l=e.get(o);l!==void 0&&(e.delete(o),l.dispose())}function a(){e=new WeakMap}return{get:n,dispose:a}}var Xi=class extends Sa{constructor(e=-1,t=1,n=1,r=-1,a=.1,s=2e3){super(),this.isOrthographicCamera=!0,this.type="OrthographicCamera",this.zoom=1,this.view=null,this.left=e,this.right=t,this.top=n,this.bottom=r,this.near=a,this.far=s,this.updateProjectionMatrix()}copy(e,t){return super.copy(e,t),this.left=e.left,this.right=e.right,this.top=e.top,this.bottom=e.bottom,this.near=e.near,this.far=e.far,this.zoom=e.zoom,this.view=e.view===null?null:Object.assign({},e.view),this}setViewOffset(e,t,n,r,a,s){this.view===null&&(this.view={enabled:!0,fullWidth:1,fullHeight:1,offsetX:0,offsetY:0,width:1,height:1}),this.view.enabled=!0,this.view.fullWidth=e,this.view.fullHeight=t,this.view.offsetX=n,this.view.offsetY=r,this.view.width=a,this.view.height=s,this.updateProjectionMatrix()}clearViewOffset(){this.view!==null&&(this.view.enabled=!1),this.updateProjectionMatrix()}updateProjectionMatrix(){let e=(this.right-this.left)/(2*this.zoom),t=(this.top-this.bottom)/(2*this.zoom),n=(this.right+this.left)/2,r=(this.top+this.bottom)/2,a=n-e,s=n+e,o=r+t,l=r-t;if(this.view!==null&&this.view.enabled){let c=(this.right-this.left)/this.view.fullWidth/this.zoom,d=(this.top-this.bottom)/this.view.fullHeight/this.zoom;a+=c*this.view.offsetX,s=a+c*this.view.width,o-=d*this.view.offsetY,l=o-d*this.view.height}this.projectionMatrix.makeOrthographic(a,s,o,l,this.near,this.far,this.coordinateSystem),this.projectionMatrixInverse.copy(this.projectionMatrix).invert()}toJSON(e){let t=super.toJSON(e);return t.object.zoom=this.zoom,t.object.left=this.left,t.object.right=this.right,t.object.top=this.top,t.object.bottom=this.bottom,t.object.near=this.near,t.object.far=this.far,this.view!==null&&(t.object.view=Object.assign({},this.view)),t}},Ni=4,Ec=[.125,.215,.35,.446,.526,.582],ei=20,ks=new Xi,vc=new Ge,Us=null,Os=0,Hs=0,Zn=(1+Math.sqrt(5))/2,Di=1/Zn,_c=[new D(1,1,1),new D(-1,1,1),new D(1,1,-1),new D(-1,1,-1),new D(0,Zn,Di),new D(0,Zn,-Di),new D(Di,0,Zn),new D(-Di,0,Zn),new D(Zn,Di,0),new D(-Zn,Di,0)],Ea=class{constructor(e){this._renderer=e,this._pingPongRenderTarget=null,this._lodMax=0,this._cubeSize=0,this._lodPlanes=[],this._sizeLods=[],this._sigmas=[],this._blurMaterial=null,this._cubemapMaterial=null,this._equirectMaterial=null,this._compileMaterial(this._blurMaterial)}fromScene(e,t=0,n=.1,r=100){Us=this._renderer.getRenderTarget(),Os=this._renderer.getActiveCubeFace(),Hs=this._renderer.getActiveMipmapLevel(),this._setSize(256);let a=this._allocateTargets();return a.depthBuffer=!0,this._sceneToCubeUV(e,n,r,a),t>0&&this._blur(a,0,0,t),this._applyPMREM(a),this._cleanup(a),a}fromEquirectangular(e,t=null){return this._fromTexture(e,t)}fromCubemap(e,t=null){return this._fromTexture(e,t)}compileCubemapShader(){this._cubemapMaterial===null&&(this._cubemapMaterial=Ac(),this._compileMaterial(this._cubemapMaterial))}compileEquirectangularShader(){this._equirectMaterial===null&&(this._equirectMaterial=wc(),this._compileMaterial(this._equirectMaterial))}dispose(){this._dispose(),this._cubemapMaterial!==null&&this._cubemapMaterial.dispose(),this._equirectMaterial!==null&&this._equirectMaterial.dispose()}_setSize(e){this._lodMax=Math.floor(Math.log2(e)),this._cubeSize=Math.pow(2,this._lodMax)}_dispose(){this._blurMaterial!==null&&this._blurMaterial.dispose(),this._pingPongRenderTarget!==null&&this._pingPongRenderTarget.dispose();for(let e=0;e<this._lodPlanes.length;e++)this._lodPlanes[e].dispose()}_cleanup(e){this._renderer.setRenderTarget(Us,Os,Hs),e.scissorTest=!1,na(e,0,0,e.width,e.height)}_fromTexture(e,t){e.mapping===Gi||e.mapping===zi?this._setSize(e.image.length===0?16:e.image[0].width||e.image[0].image.width):this._setSize(e.image.width/4),Us=this._renderer.getRenderTarget(),Os=this._renderer.getActiveCubeFace(),Hs=this._renderer.getActiveMipmapLevel();let n=t||this._allocateTargets();return this._textureToCubeUV(e,n),this._applyPMREM(n),this._cleanup(n),n}_allocateTargets(){let e=3*Math.max(this._cubeSize,112),t=4*this._cubeSize,n={magFilter:gt,minFilter:gt,generateMipmaps:!1,type:ur,format:yt,colorSpace:sn,depthBuffer:!1},r=Mc(e,t,n);if(this._pingPongRenderTarget===null||this._pingPongRenderTarget.width!==e||this._pingPongRenderTarget.height!==t){this._pingPongRenderTarget!==null&&this._dispose(),this._pingPongRenderTarget=Mc(e,t,n);let{_lodMax:a}=this;({sizeLods:this._sizeLods,lodPlanes:this._lodPlanes,sigmas:this._sigmas}=Ux(a)),this._blurMaterial=Ox(a,e,t)}return r}_compileMaterial(e){let t=new tt(this._lodPlanes[0],e);this._renderer.compile(t,ks)}_sceneToCubeUV(e,t,n,r){let o=new It(90,1,t,n),l=[1,-1,1,1,1,1],c=[1,1,1,-1,-1,-1],d=this._renderer,u=d.autoClear,h=d.toneMapping;d.getClearColor(vc),d.toneMapping=kn,d.autoClear=!1;let p=new Gt({name:"PMREM.Background",side:Ht,depthWrite:!1,depthTest:!1}),x=new tt(new pn,p),y=!1,f=e.background;f?f.isColor&&(p.color.copy(f),e.background=null,y=!0):(p.color.copy(vc),y=!0);for(let m=0;m<6;m++){let C=m%3;C===0?(o.up.set(0,l[m],0),o.lookAt(c[m],0,0)):C===1?(o.up.set(0,0,l[m]),o.lookAt(0,c[m],0)):(o.up.set(0,l[m],0),o.lookAt(0,0,c[m]));let g=this._cubeSize;na(r,C*g,m>2?g:0,g,g),d.setRenderTarget(r),y&&d.render(x,o),d.render(e,o)}x.geometry.dispose(),x.material.dispose(),d.toneMapping=h,d.autoClear=u,e.background=f}_textureToCubeUV(e,t){let n=this._renderer,r=e.mapping===Gi||e.mapping===zi;r?(this._cubemapMaterial===null&&(this._cubemapMaterial=Ac()),this._cubemapMaterial.uniforms.flipEnvMap.value=e.isRenderTargetTexture===!1?-1:1):this._equirectMaterial===null&&(this._equirectMaterial=wc());let a=r?this._cubemapMaterial:this._equirectMaterial,s=new tt(this._lodPlanes[0],a),o=a.uniforms;o.envMap.value=e;let l=this._cubeSize;na(t,0,0,3*l,2*l),n.setRenderTarget(t),n.render(s,ks)}_applyPMREM(e){let t=this._renderer,n=t.autoClear;t.autoClear=!1;for(let r=1;r<this._lodPlanes.length;r++){let a=Math.sqrt(this._sigmas[r]*this._sigmas[r]-this._sigmas[r-1]*this._sigmas[r-1]),s=_c[(r-1)%_c.length];this._blur(e,r-1,r,a,s)}t.autoClear=n}_blur(e,t,n,r,a){let s=this._pingPongRenderTarget;this._halfBlur(e,s,t,n,r,"latitudinal",a),this._halfBlur(s,e,n,n,r,"longitudinal",a)}_halfBlur(e,t,n,r,a,s,o){let l=this._renderer,c=this._blurMaterial;s!=="latitudinal"&&s!=="longitudinal"&&console.error("blur direction must be either latitudinal or longitudinal!");let d=3,u=new tt(this._lodPlanes[r],c),h=c.uniforms,p=this._sizeLods[n]-1,x=isFinite(a)?Math.PI/(2*p):2*Math.PI/(2*ei-1),y=a/x,f=isFinite(a)?1+Math.floor(d*y):ei;f>ei&&console.warn(`sigmaRadians, ${a}, is too large and will clip, as it requested ${f} samples when the maximum is set to ${ei}`);let m=[],C=0;for(let w=0;w<ei;++w){let I=w/y,S=Math.exp(-I*I/2);m.push(S),w===0?C+=S:w<f&&(C+=2*S)}for(let w=0;w<m.length;w++)m[w]=m[w]/C;h.envMap.value=e.texture,h.samples.value=f,h.weights.value=m,h.latitudinal.value=s==="latitudinal",o&&(h.poleAxis.value=o);let{_lodMax:g}=this;h.dTheta.value=x,h.mipInt.value=g-n;let _=this._sizeLods[r],R=3*_*(r>g-Ni?r-g+Ni:0),A=4*(this._cubeSize-_);na(t,R,A,3*_,2*_),l.setRenderTarget(t),l.render(u,ks)}};function Ux(i){let e=[],t=[],n=[],r=i,a=i-Ni+1+Ec.length;for(let s=0;s<a;s++){let o=Math.pow(2,r);t.push(o);let l=1/o;s>i-Ni?l=Ec[s-i+Ni-1]:s===0&&(l=0),n.push(l);let c=1/(o-2),d=-c,u=1+c,h=[d,d,u,d,u,u,d,d,u,u,d,u],p=6,x=6,y=3,f=2,m=1,C=new Float32Array(y*x*p),g=new Float32Array(f*x*p),_=new Float32Array(m*x*p);for(let A=0;A<p;A++){let w=A%3*2/3-1,I=A>2?0:-1,S=[w,I,0,w+2/3,I,0,w+2/3,I+1,0,w,I,0,w+2/3,I+1,0,w,I+1,0];C.set(S,y*x*A),g.set(h,f*x*A);let v=[A,A,A,A,A,A];_.set(v,m*x*A)}let R=new wt;R.setAttribute("position",new rt(C,y)),R.setAttribute("uv",new rt(g,f)),R.setAttribute("faceIndex",new rt(_,m)),e.push(R),r>Ni&&r--}return{lodPlanes:e,sizeLods:t,sigmas:n}}function Mc(i,e,t){let n=new on(i,e,t);return n.texture.mapping=Fa,n.texture.name="PMREM.cubeUv",n.scissorTest=!0,n}function na(i,e,t,n,r){i.viewport.set(e,t,n,r),i.scissor.set(e,t,n,r)}function Ox(i,e,t){let n=new Float32Array(ei),r=new D(0,1,0);return new ln({name:"SphericalGaussianBlur",defines:{n:ei,CUBEUV_TEXEL_WIDTH:1/e,CUBEUV_TEXEL_HEIGHT:1/t,CUBEUV_MAX_MIP:`${i}.0`},uniforms:{envMap:{value:null},samples:{value:1},weights:{value:n},latitudinal:{value:!1},dTheta:{value:0},mipInt:{value:0},poleAxis:{value:r}},vertexShader:Io(),fragmentShader:`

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
		`,blending:Nn,depthTest:!1,depthWrite:!1})}function wc(){return new ln({name:"EquirectangularToCubeUV",uniforms:{envMap:{value:null}},vertexShader:Io(),fragmentShader:`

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
		`,blending:Nn,depthTest:!1,depthWrite:!1})}function Ac(){return new ln({name:"CubemapToCubeUV",uniforms:{envMap:{value:null},flipEnvMap:{value:-1}},vertexShader:Io(),fragmentShader:`

			precision mediump float;
			precision mediump int;

			uniform float flipEnvMap;

			varying vec3 vOutputDirection;

			uniform samplerCube envMap;

			void main() {

				gl_FragColor = textureCube( envMap, vec3( flipEnvMap * vOutputDirection.x, vOutputDirection.yz ) );

			}
		`,blending:Nn,depthTest:!1,depthWrite:!1})}function Io(){return`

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
	`}function Hx(i){let e=new WeakMap,t=null;function n(o){if(o&&o.isTexture){let l=o.mapping,c=l===Xs||l===$s,d=l===Gi||l===zi;if(c||d)if(o.isRenderTargetTexture&&o.needsPMREMUpdate===!0){o.needsPMREMUpdate=!1;let u=e.get(o);return t===null&&(t=new Ea(i)),u=c?t.fromEquirectangular(o,u):t.fromCubemap(o,u),e.set(o,u),u.texture}else{if(e.has(o))return e.get(o).texture;{let u=o.image;if(c&&u&&u.height>0||d&&u&&r(u)){t===null&&(t=new Ea(i));let h=c?t.fromEquirectangular(o):t.fromCubemap(o);return e.set(o,h),o.addEventListener("dispose",a),h.texture}else return null}}}return o}function r(o){let l=0,c=6;for(let d=0;d<c;d++)o[d]!==void 0&&l++;return l===c}function a(o){let l=o.target;l.removeEventListener("dispose",a);let c=e.get(l);c!==void 0&&(e.delete(l),c.dispose())}function s(){e=new WeakMap,t!==null&&(t.dispose(),t=null)}return{get:n,dispose:s}}function Gx(i){let e={};function t(n){if(e[n]!==void 0)return e[n];let r;switch(n){case"WEBGL_depth_texture":r=i.getExtension("WEBGL_depth_texture")||i.getExtension("MOZ_WEBGL_depth_texture")||i.getExtension("WEBKIT_WEBGL_depth_texture");break;case"EXT_texture_filter_anisotropic":r=i.getExtension("EXT_texture_filter_anisotropic")||i.getExtension("MOZ_EXT_texture_filter_anisotropic")||i.getExtension("WEBKIT_EXT_texture_filter_anisotropic");break;case"WEBGL_compressed_texture_s3tc":r=i.getExtension("WEBGL_compressed_texture_s3tc")||i.getExtension("MOZ_WEBGL_compressed_texture_s3tc")||i.getExtension("WEBKIT_WEBGL_compressed_texture_s3tc");break;case"WEBGL_compressed_texture_pvrtc":r=i.getExtension("WEBGL_compressed_texture_pvrtc")||i.getExtension("WEBKIT_WEBGL_compressed_texture_pvrtc");break;default:r=i.getExtension(n)}return e[n]=r,r}return{has:function(n){return t(n)!==null},init:function(n){n.isWebGL2?(t("EXT_color_buffer_float"),t("WEBGL_clip_cull_distance")):(t("WEBGL_depth_texture"),t("OES_texture_float"),t("OES_texture_half_float"),t("OES_texture_half_float_linear"),t("OES_standard_derivatives"),t("OES_element_index_uint"),t("OES_vertex_array_object"),t("ANGLE_instanced_arrays")),t("OES_texture_float_linear"),t("EXT_color_buffer_half_float"),t("WEBGL_multisampled_render_to_texture")},get:function(n){let r=t(n);return r===null&&console.warn("THREE.WebGLRenderer: "+n+" extension not supported."),r}}}function zx(i,e,t,n){let r={},a=new WeakMap;function s(u){let h=u.target;h.index!==null&&e.remove(h.index);for(let x in h.attributes)e.remove(h.attributes[x]);for(let x in h.morphAttributes){let y=h.morphAttributes[x];for(let f=0,m=y.length;f<m;f++)e.remove(y[f])}h.removeEventListener("dispose",s),delete r[h.id];let p=a.get(h);p&&(e.remove(p),a.delete(h)),n.releaseStatesOfGeometry(h),h.isInstancedBufferGeometry===!0&&delete h._maxInstanceCount,t.memory.geometries--}function o(u,h){return r[h.id]===!0||(h.addEventListener("dispose",s),r[h.id]=!0,t.memory.geometries++),h}function l(u){let h=u.attributes;for(let x in h)e.update(h[x],i.ARRAY_BUFFER);let p=u.morphAttributes;for(let x in p){let y=p[x];for(let f=0,m=y.length;f<m;f++)e.update(y[f],i.ARRAY_BUFFER)}}function c(u){let h=[],p=u.index,x=u.attributes.position,y=0;if(p!==null){let C=p.array;y=p.version;for(let g=0,_=C.length;g<_;g+=3){let R=C[g+0],A=C[g+1],w=C[g+2];h.push(R,A,A,w,w,R)}}else if(x!==void 0){let C=x.array;y=x.version;for(let g=0,_=C.length/3-1;g<_;g+=3){let R=g+0,A=g+1,w=g+2;h.push(R,A,A,w,w,R)}}else return;let f=new(dd(h)?ba:mr)(h,1);f.version=y;let m=a.get(u);m&&e.remove(m),a.set(u,f)}function d(u){let h=a.get(u);if(h){let p=u.index;p!==null&&h.version<p.version&&c(u)}else c(u);return a.get(u)}return{get:o,update:l,getWireframeAttribute:d}}function Vx(i,e,t,n){let r=n.isWebGL2,a;function s(p){a=p}let o,l;function c(p){o=p.type,l=p.bytesPerElement}function d(p,x){i.drawElements(a,x,o,p*l),t.update(x,a,1)}function u(p,x,y){if(y===0)return;let f,m;if(r)f=i,m="drawElementsInstanced";else if(f=e.get("ANGLE_instanced_arrays"),m="drawElementsInstancedANGLE",f===null){console.error("THREE.WebGLIndexedBufferRenderer: using THREE.InstancedBufferGeometry but hardware does not support extension ANGLE_instanced_arrays.");return}f[m](a,x,o,p*l,y),t.update(x,a,y)}function h(p,x,y){if(y===0)return;let f=e.get("WEBGL_multi_draw");if(f===null)for(let m=0;m<y;m++)this.render(p[m]/l,x[m]);else{f.multiDrawElementsWEBGL(a,x,0,o,p,0,y);let m=0;for(let C=0;C<y;C++)m+=x[C];t.update(m,a,1)}}this.setMode=s,this.setIndex=c,this.render=d,this.renderInstances=u,this.renderMultiDraw=h}function Wx(i){let e={geometries:0,textures:0},t={frame:0,calls:0,triangles:0,points:0,lines:0};function n(a,s,o){switch(t.calls++,s){case i.TRIANGLES:t.triangles+=o*(a/3);break;case i.LINES:t.lines+=o*(a/2);break;case i.LINE_STRIP:t.lines+=o*(a-1);break;case i.LINE_LOOP:t.lines+=o*a;break;case i.POINTS:t.points+=o*a;break;default:console.error("THREE.WebGLInfo: Unknown draw mode:",s);break}}function r(){t.calls=0,t.triangles=0,t.points=0,t.lines=0}return{memory:e,render:t,programs:null,autoReset:!0,reset:r,update:n}}function qx(i,e){return i[0]-e[0]}function Xx(i,e){return Math.abs(e[1])-Math.abs(i[1])}function $x(i,e,t){let n={},r=new Float32Array(8),a=new WeakMap,s=new bt,o=[];for(let c=0;c<8;c++)o[c]=[c,0];function l(c,d,u){let h=c.morphTargetInfluences;if(e.isWebGL2===!0){let p=d.morphAttributes.position||d.morphAttributes.normal||d.morphAttributes.color,x=p!==void 0?p.length:0,y=a.get(d);if(y===void 0||y.count!==x){let L=function(){G.dispose(),a.delete(d),d.removeEventListener("dispose",L)};y!==void 0&&y.texture.dispose();let C=d.morphAttributes.position!==void 0,g=d.morphAttributes.normal!==void 0,_=d.morphAttributes.color!==void 0,R=d.morphAttributes.position||[],A=d.morphAttributes.normal||[],w=d.morphAttributes.color||[],I=0;C===!0&&(I=1),g===!0&&(I=2),_===!0&&(I=3);let S=d.attributes.position.count*I,v=1;S>e.maxTextureSize&&(v=Math.ceil(S/e.maxTextureSize),S=e.maxTextureSize);let P=new Float32Array(S*v*4*x),G=new ya(P,S,v,x);G.type=Fn,G.needsUpdate=!0;let $=I*4;for(let N=0;N<x;N++){let V=R[N],Y=A[N],X=w[N],q=S*v*4*N;for(let Q=0;Q<V.count;Q++){let ne=Q*$;C===!0&&(s.fromBufferAttribute(V,Q),P[q+ne+0]=s.x,P[q+ne+1]=s.y,P[q+ne+2]=s.z,P[q+ne+3]=0),g===!0&&(s.fromBufferAttribute(Y,Q),P[q+ne+4]=s.x,P[q+ne+5]=s.y,P[q+ne+6]=s.z,P[q+ne+7]=0),_===!0&&(s.fromBufferAttribute(X,Q),P[q+ne+8]=s.x,P[q+ne+9]=s.y,P[q+ne+10]=s.z,P[q+ne+11]=X.itemSize===4?s.w:1)}}y={count:x,texture:G,size:new Ae(S,v)},a.set(d,y),d.addEventListener("dispose",L)}let f=0;for(let C=0;C<h.length;C++)f+=h[C];let m=d.morphTargetsRelative?1:1-f;u.getUniforms().setValue(i,"morphTargetBaseInfluence",m),u.getUniforms().setValue(i,"morphTargetInfluences",h),u.getUniforms().setValue(i,"morphTargetsTexture",y.texture,t),u.getUniforms().setValue(i,"morphTargetsTextureSize",y.size)}else{let p=h===void 0?0:h.length,x=n[d.id];if(x===void 0||x.length!==p){x=[];for(let g=0;g<p;g++)x[g]=[g,0];n[d.id]=x}for(let g=0;g<p;g++){let _=x[g];_[0]=g,_[1]=h[g]}x.sort(Xx);for(let g=0;g<8;g++)g<p&&x[g][1]?(o[g][0]=x[g][0],o[g][1]=x[g][1]):(o[g][0]=Number.MAX_SAFE_INTEGER,o[g][1]=0);o.sort(qx);let y=d.morphAttributes.position,f=d.morphAttributes.normal,m=0;for(let g=0;g<8;g++){let _=o[g],R=_[0],A=_[1];R!==Number.MAX_SAFE_INTEGER&&A?(y&&d.getAttribute("morphTarget"+g)!==y[R]&&d.setAttribute("morphTarget"+g,y[R]),f&&d.getAttribute("morphNormal"+g)!==f[R]&&d.setAttribute("morphNormal"+g,f[R]),r[g]=A,m+=A):(y&&d.hasAttribute("morphTarget"+g)===!0&&d.deleteAttribute("morphTarget"+g),f&&d.hasAttribute("morphNormal"+g)===!0&&d.deleteAttribute("morphNormal"+g),r[g]=0)}let C=d.morphTargetsRelative?1:1-m;u.getUniforms().setValue(i,"morphTargetBaseInfluence",C),u.getUniforms().setValue(i,"morphTargetInfluences",r)}}return{update:l}}function Yx(i,e,t,n){let r=new WeakMap;function a(l){let c=n.render.frame,d=l.geometry,u=e.get(l,d);if(r.get(u)!==c&&(e.update(u),r.set(u,c)),l.isInstancedMesh&&(l.hasEventListener("dispose",o)===!1&&l.addEventListener("dispose",o),r.get(l)!==c&&(t.update(l.instanceMatrix,i.ARRAY_BUFFER),l.instanceColor!==null&&t.update(l.instanceColor,i.ARRAY_BUFFER),r.set(l,c))),l.isSkinnedMesh){let h=l.skeleton;r.get(h)!==c&&(h.update(),r.set(h,c))}return u}function s(){r=new WeakMap}function o(l){let c=l.target;c.removeEventListener("dispose",o),t.remove(c.instanceMatrix),c.instanceColor!==null&&t.remove(c.instanceColor)}return{update:a,dispose:s}}var va=class extends Pt{constructor(e,t,n,r,a,s,o,l,c,d){if(d=d!==void 0?d:ni,d!==ni&&d!==Wi)throw new Error("DepthTexture format must be either THREE.DepthFormat or THREE.DepthStencilFormat");n===void 0&&d===ni&&(n=Pn),n===void 0&&d===Wi&&(n=ti),super(null,r,a,s,o,l,d,n,c),this.isDepthTexture=!0,this.image={width:e,height:t},this.magFilter=o!==void 0?o:lt,this.minFilter=l!==void 0?l:lt,this.flipY=!1,this.generateMipmaps=!1,this.compareFunction=null}copy(e){return super.copy(e),this.compareFunction=e.compareFunction,this}toJSON(e){let t=super.toJSON(e);return this.compareFunction!==null&&(t.compareFunction=this.compareFunction),t}},md=new Pt,fd=new va(1,1);fd.compareFunction=ld;var xd=new ya,gd=new Zs,yd=new Ca,Tc=[],Rc=[],Bc=new Float32Array(16),Lc=new Float32Array(9),Dc=new Float32Array(4);function ji(i,e,t){let n=i[0];if(n<=0||n>0)return i;let r=e*t,a=Tc[r];if(a===void 0&&(a=new Float32Array(r),Tc[r]=a),e!==0){n.toArray(a,0);for(let s=1,o=0;s!==e;++s)o+=t,i[s].toArray(a,o)}return a}function ut(i,e){if(i.length!==e.length)return!1;for(let t=0,n=i.length;t<n;t++)if(i[t]!==e[t])return!1;return!0}function ht(i,e){for(let t=0,n=e.length;t<n;t++)i[t]=e[t]}function ka(i,e){let t=Rc[e];t===void 0&&(t=new Int32Array(e),Rc[e]=t);for(let n=0;n!==e;++n)t[n]=i.allocateTextureUnit();return t}function jx(i,e){let t=this.cache;t[0]!==e&&(i.uniform1f(this.addr,e),t[0]=e)}function Kx(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y)&&(i.uniform2f(this.addr,e.x,e.y),t[0]=e.x,t[1]=e.y);else{if(ut(t,e))return;i.uniform2fv(this.addr,e),ht(t,e)}}function Jx(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y||t[2]!==e.z)&&(i.uniform3f(this.addr,e.x,e.y,e.z),t[0]=e.x,t[1]=e.y,t[2]=e.z);else if(e.r!==void 0)(t[0]!==e.r||t[1]!==e.g||t[2]!==e.b)&&(i.uniform3f(this.addr,e.r,e.g,e.b),t[0]=e.r,t[1]=e.g,t[2]=e.b);else{if(ut(t,e))return;i.uniform3fv(this.addr,e),ht(t,e)}}function Zx(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y||t[2]!==e.z||t[3]!==e.w)&&(i.uniform4f(this.addr,e.x,e.y,e.z,e.w),t[0]=e.x,t[1]=e.y,t[2]=e.z,t[3]=e.w);else{if(ut(t,e))return;i.uniform4fv(this.addr,e),ht(t,e)}}function Qx(i,e){let t=this.cache,n=e.elements;if(n===void 0){if(ut(t,e))return;i.uniformMatrix2fv(this.addr,!1,e),ht(t,e)}else{if(ut(t,n))return;Dc.set(n),i.uniformMatrix2fv(this.addr,!1,Dc),ht(t,n)}}function eg(i,e){let t=this.cache,n=e.elements;if(n===void 0){if(ut(t,e))return;i.uniformMatrix3fv(this.addr,!1,e),ht(t,e)}else{if(ut(t,n))return;Lc.set(n),i.uniformMatrix3fv(this.addr,!1,Lc),ht(t,n)}}function tg(i,e){let t=this.cache,n=e.elements;if(n===void 0){if(ut(t,e))return;i.uniformMatrix4fv(this.addr,!1,e),ht(t,e)}else{if(ut(t,n))return;Bc.set(n),i.uniformMatrix4fv(this.addr,!1,Bc),ht(t,n)}}function ng(i,e){let t=this.cache;t[0]!==e&&(i.uniform1i(this.addr,e),t[0]=e)}function ig(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y)&&(i.uniform2i(this.addr,e.x,e.y),t[0]=e.x,t[1]=e.y);else{if(ut(t,e))return;i.uniform2iv(this.addr,e),ht(t,e)}}function rg(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y||t[2]!==e.z)&&(i.uniform3i(this.addr,e.x,e.y,e.z),t[0]=e.x,t[1]=e.y,t[2]=e.z);else{if(ut(t,e))return;i.uniform3iv(this.addr,e),ht(t,e)}}function ag(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y||t[2]!==e.z||t[3]!==e.w)&&(i.uniform4i(this.addr,e.x,e.y,e.z,e.w),t[0]=e.x,t[1]=e.y,t[2]=e.z,t[3]=e.w);else{if(ut(t,e))return;i.uniform4iv(this.addr,e),ht(t,e)}}function sg(i,e){let t=this.cache;t[0]!==e&&(i.uniform1ui(this.addr,e),t[0]=e)}function og(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y)&&(i.uniform2ui(this.addr,e.x,e.y),t[0]=e.x,t[1]=e.y);else{if(ut(t,e))return;i.uniform2uiv(this.addr,e),ht(t,e)}}function lg(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y||t[2]!==e.z)&&(i.uniform3ui(this.addr,e.x,e.y,e.z),t[0]=e.x,t[1]=e.y,t[2]=e.z);else{if(ut(t,e))return;i.uniform3uiv(this.addr,e),ht(t,e)}}function cg(i,e){let t=this.cache;if(e.x!==void 0)(t[0]!==e.x||t[1]!==e.y||t[2]!==e.z||t[3]!==e.w)&&(i.uniform4ui(this.addr,e.x,e.y,e.z,e.w),t[0]=e.x,t[1]=e.y,t[2]=e.z,t[3]=e.w);else{if(ut(t,e))return;i.uniform4uiv(this.addr,e),ht(t,e)}}function dg(i,e,t){let n=this.cache,r=t.allocateTextureUnit();n[0]!==r&&(i.uniform1i(this.addr,r),n[0]=r);let a=this.type===i.SAMPLER_2D_SHADOW?fd:md;t.setTexture2D(e||a,r)}function ug(i,e,t){let n=this.cache,r=t.allocateTextureUnit();n[0]!==r&&(i.uniform1i(this.addr,r),n[0]=r),t.setTexture3D(e||gd,r)}function hg(i,e,t){let n=this.cache,r=t.allocateTextureUnit();n[0]!==r&&(i.uniform1i(this.addr,r),n[0]=r),t.setTextureCube(e||yd,r)}function pg(i,e,t){let n=this.cache,r=t.allocateTextureUnit();n[0]!==r&&(i.uniform1i(this.addr,r),n[0]=r),t.setTexture2DArray(e||xd,r)}function mg(i){switch(i){case 5126:return jx;case 35664:return Kx;case 35665:return Jx;case 35666:return Zx;case 35674:return Qx;case 35675:return eg;case 35676:return tg;case 5124:case 35670:return ng;case 35667:case 35671:return ig;case 35668:case 35672:return rg;case 35669:case 35673:return ag;case 5125:return sg;case 36294:return og;case 36295:return lg;case 36296:return cg;case 35678:case 36198:case 36298:case 36306:case 35682:return dg;case 35679:case 36299:case 36307:return ug;case 35680:case 36300:case 36308:case 36293:return hg;case 36289:case 36303:case 36311:case 36292:return pg}}function fg(i,e){i.uniform1fv(this.addr,e)}function xg(i,e){let t=ji(e,this.size,2);i.uniform2fv(this.addr,t)}function gg(i,e){let t=ji(e,this.size,3);i.uniform3fv(this.addr,t)}function yg(i,e){let t=ji(e,this.size,4);i.uniform4fv(this.addr,t)}function bg(i,e){let t=ji(e,this.size,4);i.uniformMatrix2fv(this.addr,!1,t)}function Sg(i,e){let t=ji(e,this.size,9);i.uniformMatrix3fv(this.addr,!1,t)}function Cg(i,e){let t=ji(e,this.size,16);i.uniformMatrix4fv(this.addr,!1,t)}function Eg(i,e){i.uniform1iv(this.addr,e)}function vg(i,e){i.uniform2iv(this.addr,e)}function _g(i,e){i.uniform3iv(this.addr,e)}function Mg(i,e){i.uniform4iv(this.addr,e)}function wg(i,e){i.uniform1uiv(this.addr,e)}function Ag(i,e){i.uniform2uiv(this.addr,e)}function Tg(i,e){i.uniform3uiv(this.addr,e)}function Rg(i,e){i.uniform4uiv(this.addr,e)}function Bg(i,e,t){let n=this.cache,r=e.length,a=ka(t,r);ut(n,a)||(i.uniform1iv(this.addr,a),ht(n,a));for(let s=0;s!==r;++s)t.setTexture2D(e[s]||md,a[s])}function Lg(i,e,t){let n=this.cache,r=e.length,a=ka(t,r);ut(n,a)||(i.uniform1iv(this.addr,a),ht(n,a));for(let s=0;s!==r;++s)t.setTexture3D(e[s]||gd,a[s])}function Dg(i,e,t){let n=this.cache,r=e.length,a=ka(t,r);ut(n,a)||(i.uniform1iv(this.addr,a),ht(n,a));for(let s=0;s!==r;++s)t.setTextureCube(e[s]||yd,a[s])}function Ig(i,e,t){let n=this.cache,r=e.length,a=ka(t,r);ut(n,a)||(i.uniform1iv(this.addr,a),ht(n,a));for(let s=0;s!==r;++s)t.setTexture2DArray(e[s]||xd,a[s])}function Pg(i){switch(i){case 5126:return fg;case 35664:return xg;case 35665:return gg;case 35666:return yg;case 35674:return bg;case 35675:return Sg;case 35676:return Cg;case 5124:case 35670:return Eg;case 35667:case 35671:return vg;case 35668:case 35672:return _g;case 35669:case 35673:return Mg;case 5125:return wg;case 36294:return Ag;case 36295:return Tg;case 36296:return Rg;case 35678:case 36198:case 36298:case 36306:case 35682:return Bg;case 35679:case 36299:case 36307:return Lg;case 35680:case 36300:case 36308:case 36293:return Dg;case 36289:case 36303:case 36311:case 36292:return Ig}}var to=class{constructor(e,t,n){this.id=e,this.addr=n,this.cache=[],this.type=t.type,this.setValue=mg(t.type)}},no=class{constructor(e,t,n){this.id=e,this.addr=n,this.cache=[],this.type=t.type,this.size=t.size,this.setValue=Pg(t.type)}},io=class{constructor(e){this.id=e,this.seq=[],this.map={}}setValue(e,t,n){let r=this.seq;for(let a=0,s=r.length;a!==s;++a){let o=r[a];o.setValue(e,t[o.id],n)}}},Gs=/(\w+)(\])?(\[|\.)?/g;function Ic(i,e){i.seq.push(e),i.map[e.id]=e}function Fg(i,e,t){let n=i.name,r=n.length;for(Gs.lastIndex=0;;){let a=Gs.exec(n),s=Gs.lastIndex,o=a[1],l=a[2]==="]",c=a[3];if(l&&(o=o|0),c===void 0||c==="["&&s+2===r){Ic(t,c===void 0?new to(o,i,e):new no(o,i,e));break}else{let u=t.map[o];u===void 0&&(u=new io(o),Ic(t,u)),t=u}}}var Hi=class{constructor(e,t){this.seq=[],this.map={};let n=e.getProgramParameter(t,e.ACTIVE_UNIFORMS);for(let r=0;r<n;++r){let a=e.getActiveUniform(t,r),s=e.getUniformLocation(t,a.name);Fg(a,s,this)}}setValue(e,t,n,r){let a=this.map[t];a!==void 0&&a.setValue(e,n,r)}setOptional(e,t,n){let r=t[n];r!==void 0&&this.setValue(e,n,r)}static upload(e,t,n,r){for(let a=0,s=t.length;a!==s;++a){let o=t[a],l=n[o.id];l.needsUpdate!==!1&&o.setValue(e,l.value,r)}}static seqWithValue(e,t){let n=[];for(let r=0,a=e.length;r!==a;++r){let s=e[r];s.id in t&&n.push(s)}return n}};function Pc(i,e,t){let n=i.createShader(e);return i.shaderSource(n,t),i.compileShader(n),n}var Ng=37297,kg=0;function Ug(i,e){let t=i.split(`
`),n=[],r=Math.max(e-6,0),a=Math.min(e+6,t.length);for(let s=r;s<a;s++){let o=s+1;n.push(`${o===e?">":" "} ${o}: ${t[s]}`)}return n.join(`
`)}function Og(i){let e=je.getPrimaries(je.workingColorSpace),t=je.getPrimaries(i),n;switch(e===t?n="":e===ha&&t===ua?n="LinearDisplayP3ToLinearSRGB":e===ua&&t===ha&&(n="LinearSRGBToLinearDisplayP3"),i){case sn:case Na:return[n,"LinearTransferOETF"];case St:case Lo:return[n,"sRGBTransferOETF"];default:return console.warn("THREE.WebGLProgram: Unsupported color space:",i),[n,"LinearTransferOETF"]}}function Fc(i,e,t){let n=i.getShaderParameter(e,i.COMPILE_STATUS),r=i.getShaderInfoLog(e).trim();if(n&&r==="")return"";let a=/ERROR: 0:(\d+)/.exec(r);if(a){let s=parseInt(a[1]);return t.toUpperCase()+`

`+r+`

`+Ug(i.getShaderSource(e),s)}else return r}function Hg(i,e){let t=Og(e);return`vec4 ${i}( vec4 value ) { return ${t[0]}( ${t[1]}( value ) ); }`}function Gg(i,e){let t;switch(e){case Xh:t="Linear";break;case $h:t="Reinhard";break;case Yh:t="OptimizedCineon";break;case jh:t="ACESFilmic";break;case Jh:t="AgX";break;case Kh:t="Custom";break;default:console.warn("THREE.WebGLProgram: Unsupported toneMapping:",e),t="Linear"}return"vec3 "+i+"( vec3 color ) { return "+t+"ToneMapping( color ); }"}function zg(i){return[i.extensionDerivatives||i.envMapCubeUVHeight||i.bumpMap||i.normalMapTangentSpace||i.clearcoatNormalMap||i.flatShading||i.shaderID==="physical"?"#extension GL_OES_standard_derivatives : enable":"",(i.extensionFragDepth||i.logarithmicDepthBuffer)&&i.rendererExtensionFragDepth?"#extension GL_EXT_frag_depth : enable":"",i.extensionDrawBuffers&&i.rendererExtensionDrawBuffers?"#extension GL_EXT_draw_buffers : require":"",(i.extensionShaderTextureLOD||i.envMap||i.transmission)&&i.rendererExtensionShaderTextureLod?"#extension GL_EXT_shader_texture_lod : enable":""].filter(ki).join(`
`)}function Vg(i){return[i.extensionClipCullDistance?"#extension GL_ANGLE_clip_cull_distance : require":""].filter(ki).join(`
`)}function Wg(i){let e=[];for(let t in i){let n=i[t];n!==!1&&e.push("#define "+t+" "+n)}return e.join(`
`)}function qg(i,e){let t={},n=i.getProgramParameter(e,i.ACTIVE_ATTRIBUTES);for(let r=0;r<n;r++){let a=i.getActiveAttrib(e,r),s=a.name,o=1;a.type===i.FLOAT_MAT2&&(o=2),a.type===i.FLOAT_MAT3&&(o=3),a.type===i.FLOAT_MAT4&&(o=4),t[s]={type:a.type,location:i.getAttribLocation(e,s),locationSize:o}}return t}function ki(i){return i!==""}function Nc(i,e){let t=e.numSpotLightShadows+e.numSpotLightMaps-e.numSpotLightShadowsWithMaps;return i.replace(/NUM_DIR_LIGHTS/g,e.numDirLights).replace(/NUM_SPOT_LIGHTS/g,e.numSpotLights).replace(/NUM_SPOT_LIGHT_MAPS/g,e.numSpotLightMaps).replace(/NUM_SPOT_LIGHT_COORDS/g,t).replace(/NUM_RECT_AREA_LIGHTS/g,e.numRectAreaLights).replace(/NUM_POINT_LIGHTS/g,e.numPointLights).replace(/NUM_HEMI_LIGHTS/g,e.numHemiLights).replace(/NUM_DIR_LIGHT_SHADOWS/g,e.numDirLightShadows).replace(/NUM_SPOT_LIGHT_SHADOWS_WITH_MAPS/g,e.numSpotLightShadowsWithMaps).replace(/NUM_SPOT_LIGHT_SHADOWS/g,e.numSpotLightShadows).replace(/NUM_POINT_LIGHT_SHADOWS/g,e.numPointLightShadows)}function kc(i,e){return i.replace(/NUM_CLIPPING_PLANES/g,e.numClippingPlanes).replace(/UNION_CLIPPING_PLANES/g,e.numClippingPlanes-e.numClipIntersection)}var Xg=/^[ \t]*#include +<([\w\d./]+)>/gm;function ro(i){return i.replace(Xg,Yg)}var $g=new Map([["encodings_fragment","colorspace_fragment"],["encodings_pars_fragment","colorspace_pars_fragment"],["output_fragment","opaque_fragment"]]);function Yg(i,e){let t=ke[e];if(t===void 0){let n=$g.get(e);if(n!==void 0)t=ke[n],console.warn('THREE.WebGLRenderer: Shader chunk "%s" has been deprecated. Use "%s" instead.',e,n);else throw new Error("Can not resolve #include <"+e+">")}return ro(t)}var jg=/#pragma unroll_loop_start\s+for\s*\(\s*int\s+i\s*=\s*(\d+)\s*;\s*i\s*<\s*(\d+)\s*;\s*i\s*\+\+\s*\)\s*{([\s\S]+?)}\s+#pragma unroll_loop_end/g;function Uc(i){return i.replace(jg,Kg)}function Kg(i,e,t,n){let r="";for(let a=parseInt(e);a<parseInt(t);a++)r+=n.replace(/\[\s*i\s*\]/g,"[ "+a+" ]").replace(/UNROLLED_LOOP_INDEX/g,a);return r}function Oc(i){let e="precision "+i.precision+` float;
precision `+i.precision+" int;";return i.precision==="highp"?e+=`
#define HIGH_PRECISION`:i.precision==="mediump"?e+=`
#define MEDIUM_PRECISION`:i.precision==="lowp"&&(e+=`
#define LOW_PRECISION`),e}function Jg(i){let e="SHADOWMAP_TYPE_BASIC";return i.shadowMapType===Jc?e="SHADOWMAP_TYPE_PCF":i.shadowMapType===Sh?e="SHADOWMAP_TYPE_PCF_SOFT":i.shadowMapType===En&&(e="SHADOWMAP_TYPE_VSM"),e}function Zg(i){let e="ENVMAP_TYPE_CUBE";if(i.envMap)switch(i.envMapMode){case Gi:case zi:e="ENVMAP_TYPE_CUBE";break;case Fa:e="ENVMAP_TYPE_CUBE_UV";break}return e}function Qg(i){let e="ENVMAP_MODE_REFLECTION";if(i.envMap)switch(i.envMapMode){case zi:e="ENVMAP_MODE_REFRACTION";break}return e}function e0(i){let e="ENVMAP_BLENDING_NONE";if(i.envMap)switch(i.combine){case To:e="ENVMAP_BLENDING_MULTIPLY";break;case Wh:e="ENVMAP_BLENDING_MIX";break;case qh:e="ENVMAP_BLENDING_ADD";break}return e}function t0(i){let e=i.envMapCubeUVHeight;if(e===null)return null;let t=Math.log2(e)-2,n=1/e;return{texelWidth:1/(3*Math.max(Math.pow(2,t),7*16)),texelHeight:n,maxMip:t}}function n0(i,e,t,n){let r=i.getContext(),a=t.defines,s=t.vertexShader,o=t.fragmentShader,l=Jg(t),c=Zg(t),d=Qg(t),u=e0(t),h=t0(t),p=t.isWebGL2?"":zg(t),x=Vg(t),y=Wg(a),f=r.createProgram(),m,C,g=t.glslVersion?"#version "+t.glslVersion+`
`:"";t.isRawShaderMaterial?(m=["#define SHADER_TYPE "+t.shaderType,"#define SHADER_NAME "+t.shaderName,y].filter(ki).join(`
`),m.length>0&&(m+=`
`),C=[p,"#define SHADER_TYPE "+t.shaderType,"#define SHADER_NAME "+t.shaderName,y].filter(ki).join(`
`),C.length>0&&(C+=`
`)):(m=[Oc(t),"#define SHADER_TYPE "+t.shaderType,"#define SHADER_NAME "+t.shaderName,y,t.extensionClipCullDistance?"#define USE_CLIP_DISTANCE":"",t.batching?"#define USE_BATCHING":"",t.instancing?"#define USE_INSTANCING":"",t.instancingColor?"#define USE_INSTANCING_COLOR":"",t.useFog&&t.fog?"#define USE_FOG":"",t.useFog&&t.fogExp2?"#define FOG_EXP2":"",t.map?"#define USE_MAP":"",t.envMap?"#define USE_ENVMAP":"",t.envMap?"#define "+d:"",t.lightMap?"#define USE_LIGHTMAP":"",t.aoMap?"#define USE_AOMAP":"",t.bumpMap?"#define USE_BUMPMAP":"",t.normalMap?"#define USE_NORMALMAP":"",t.normalMapObjectSpace?"#define USE_NORMALMAP_OBJECTSPACE":"",t.normalMapTangentSpace?"#define USE_NORMALMAP_TANGENTSPACE":"",t.displacementMap?"#define USE_DISPLACEMENTMAP":"",t.emissiveMap?"#define USE_EMISSIVEMAP":"",t.anisotropy?"#define USE_ANISOTROPY":"",t.anisotropyMap?"#define USE_ANISOTROPYMAP":"",t.clearcoatMap?"#define USE_CLEARCOATMAP":"",t.clearcoatRoughnessMap?"#define USE_CLEARCOAT_ROUGHNESSMAP":"",t.clearcoatNormalMap?"#define USE_CLEARCOAT_NORMALMAP":"",t.iridescenceMap?"#define USE_IRIDESCENCEMAP":"",t.iridescenceThicknessMap?"#define USE_IRIDESCENCE_THICKNESSMAP":"",t.specularMap?"#define USE_SPECULARMAP":"",t.specularColorMap?"#define USE_SPECULAR_COLORMAP":"",t.specularIntensityMap?"#define USE_SPECULAR_INTENSITYMAP":"",t.roughnessMap?"#define USE_ROUGHNESSMAP":"",t.metalnessMap?"#define USE_METALNESSMAP":"",t.alphaMap?"#define USE_ALPHAMAP":"",t.alphaHash?"#define USE_ALPHAHASH":"",t.transmission?"#define USE_TRANSMISSION":"",t.transmissionMap?"#define USE_TRANSMISSIONMAP":"",t.thicknessMap?"#define USE_THICKNESSMAP":"",t.sheenColorMap?"#define USE_SHEEN_COLORMAP":"",t.sheenRoughnessMap?"#define USE_SHEEN_ROUGHNESSMAP":"",t.mapUv?"#define MAP_UV "+t.mapUv:"",t.alphaMapUv?"#define ALPHAMAP_UV "+t.alphaMapUv:"",t.lightMapUv?"#define LIGHTMAP_UV "+t.lightMapUv:"",t.aoMapUv?"#define AOMAP_UV "+t.aoMapUv:"",t.emissiveMapUv?"#define EMISSIVEMAP_UV "+t.emissiveMapUv:"",t.bumpMapUv?"#define BUMPMAP_UV "+t.bumpMapUv:"",t.normalMapUv?"#define NORMALMAP_UV "+t.normalMapUv:"",t.displacementMapUv?"#define DISPLACEMENTMAP_UV "+t.displacementMapUv:"",t.metalnessMapUv?"#define METALNESSMAP_UV "+t.metalnessMapUv:"",t.roughnessMapUv?"#define ROUGHNESSMAP_UV "+t.roughnessMapUv:"",t.anisotropyMapUv?"#define ANISOTROPYMAP_UV "+t.anisotropyMapUv:"",t.clearcoatMapUv?"#define CLEARCOATMAP_UV "+t.clearcoatMapUv:"",t.clearcoatNormalMapUv?"#define CLEARCOAT_NORMALMAP_UV "+t.clearcoatNormalMapUv:"",t.clearcoatRoughnessMapUv?"#define CLEARCOAT_ROUGHNESSMAP_UV "+t.clearcoatRoughnessMapUv:"",t.iridescenceMapUv?"#define IRIDESCENCEMAP_UV "+t.iridescenceMapUv:"",t.iridescenceThicknessMapUv?"#define IRIDESCENCE_THICKNESSMAP_UV "+t.iridescenceThicknessMapUv:"",t.sheenColorMapUv?"#define SHEEN_COLORMAP_UV "+t.sheenColorMapUv:"",t.sheenRoughnessMapUv?"#define SHEEN_ROUGHNESSMAP_UV "+t.sheenRoughnessMapUv:"",t.specularMapUv?"#define SPECULARMAP_UV "+t.specularMapUv:"",t.specularColorMapUv?"#define SPECULAR_COLORMAP_UV "+t.specularColorMapUv:"",t.specularIntensityMapUv?"#define SPECULAR_INTENSITYMAP_UV "+t.specularIntensityMapUv:"",t.transmissionMapUv?"#define TRANSMISSIONMAP_UV "+t.transmissionMapUv:"",t.thicknessMapUv?"#define THICKNESSMAP_UV "+t.thicknessMapUv:"",t.vertexTangents&&t.flatShading===!1?"#define USE_TANGENT":"",t.vertexColors?"#define USE_COLOR":"",t.vertexAlphas?"#define USE_COLOR_ALPHA":"",t.vertexUv1s?"#define USE_UV1":"",t.vertexUv2s?"#define USE_UV2":"",t.vertexUv3s?"#define USE_UV3":"",t.pointsUvs?"#define USE_POINTS_UV":"",t.flatShading?"#define FLAT_SHADED":"",t.skinning?"#define USE_SKINNING":"",t.morphTargets?"#define USE_MORPHTARGETS":"",t.morphNormals&&t.flatShading===!1?"#define USE_MORPHNORMALS":"",t.morphColors&&t.isWebGL2?"#define USE_MORPHCOLORS":"",t.morphTargetsCount>0&&t.isWebGL2?"#define MORPHTARGETS_TEXTURE":"",t.morphTargetsCount>0&&t.isWebGL2?"#define MORPHTARGETS_TEXTURE_STRIDE "+t.morphTextureStride:"",t.morphTargetsCount>0&&t.isWebGL2?"#define MORPHTARGETS_COUNT "+t.morphTargetsCount:"",t.doubleSided?"#define DOUBLE_SIDED":"",t.flipSided?"#define FLIP_SIDED":"",t.shadowMapEnabled?"#define USE_SHADOWMAP":"",t.shadowMapEnabled?"#define "+l:"",t.sizeAttenuation?"#define USE_SIZEATTENUATION":"",t.numLightProbes>0?"#define USE_LIGHT_PROBES":"",t.useLegacyLights?"#define LEGACY_LIGHTS":"",t.logarithmicDepthBuffer?"#define USE_LOGDEPTHBUF":"",t.logarithmicDepthBuffer&&t.rendererExtensionFragDepth?"#define USE_LOGDEPTHBUF_EXT":"","uniform mat4 modelMatrix;","uniform mat4 modelViewMatrix;","uniform mat4 projectionMatrix;","uniform mat4 viewMatrix;","uniform mat3 normalMatrix;","uniform vec3 cameraPosition;","uniform bool isOrthographic;","#ifdef USE_INSTANCING","	attribute mat4 instanceMatrix;","#endif","#ifdef USE_INSTANCING_COLOR","	attribute vec3 instanceColor;","#endif","attribute vec3 position;","attribute vec3 normal;","attribute vec2 uv;","#ifdef USE_UV1","	attribute vec2 uv1;","#endif","#ifdef USE_UV2","	attribute vec2 uv2;","#endif","#ifdef USE_UV3","	attribute vec2 uv3;","#endif","#ifdef USE_TANGENT","	attribute vec4 tangent;","#endif","#if defined( USE_COLOR_ALPHA )","	attribute vec4 color;","#elif defined( USE_COLOR )","	attribute vec3 color;","#endif","#if ( defined( USE_MORPHTARGETS ) && ! defined( MORPHTARGETS_TEXTURE ) )","	attribute vec3 morphTarget0;","	attribute vec3 morphTarget1;","	attribute vec3 morphTarget2;","	attribute vec3 morphTarget3;","	#ifdef USE_MORPHNORMALS","		attribute vec3 morphNormal0;","		attribute vec3 morphNormal1;","		attribute vec3 morphNormal2;","		attribute vec3 morphNormal3;","	#else","		attribute vec3 morphTarget4;","		attribute vec3 morphTarget5;","		attribute vec3 morphTarget6;","		attribute vec3 morphTarget7;","	#endif","#endif","#ifdef USE_SKINNING","	attribute vec4 skinIndex;","	attribute vec4 skinWeight;","#endif",`
`].filter(ki).join(`
`),C=[p,Oc(t),"#define SHADER_TYPE "+t.shaderType,"#define SHADER_NAME "+t.shaderName,y,t.useFog&&t.fog?"#define USE_FOG":"",t.useFog&&t.fogExp2?"#define FOG_EXP2":"",t.map?"#define USE_MAP":"",t.matcap?"#define USE_MATCAP":"",t.envMap?"#define USE_ENVMAP":"",t.envMap?"#define "+c:"",t.envMap?"#define "+d:"",t.envMap?"#define "+u:"",h?"#define CUBEUV_TEXEL_WIDTH "+h.texelWidth:"",h?"#define CUBEUV_TEXEL_HEIGHT "+h.texelHeight:"",h?"#define CUBEUV_MAX_MIP "+h.maxMip+".0":"",t.lightMap?"#define USE_LIGHTMAP":"",t.aoMap?"#define USE_AOMAP":"",t.bumpMap?"#define USE_BUMPMAP":"",t.normalMap?"#define USE_NORMALMAP":"",t.normalMapObjectSpace?"#define USE_NORMALMAP_OBJECTSPACE":"",t.normalMapTangentSpace?"#define USE_NORMALMAP_TANGENTSPACE":"",t.emissiveMap?"#define USE_EMISSIVEMAP":"",t.anisotropy?"#define USE_ANISOTROPY":"",t.anisotropyMap?"#define USE_ANISOTROPYMAP":"",t.clearcoat?"#define USE_CLEARCOAT":"",t.clearcoatMap?"#define USE_CLEARCOATMAP":"",t.clearcoatRoughnessMap?"#define USE_CLEARCOAT_ROUGHNESSMAP":"",t.clearcoatNormalMap?"#define USE_CLEARCOAT_NORMALMAP":"",t.iridescence?"#define USE_IRIDESCENCE":"",t.iridescenceMap?"#define USE_IRIDESCENCEMAP":"",t.iridescenceThicknessMap?"#define USE_IRIDESCENCE_THICKNESSMAP":"",t.specularMap?"#define USE_SPECULARMAP":"",t.specularColorMap?"#define USE_SPECULAR_COLORMAP":"",t.specularIntensityMap?"#define USE_SPECULAR_INTENSITYMAP":"",t.roughnessMap?"#define USE_ROUGHNESSMAP":"",t.metalnessMap?"#define USE_METALNESSMAP":"",t.alphaMap?"#define USE_ALPHAMAP":"",t.alphaTest?"#define USE_ALPHATEST":"",t.alphaHash?"#define USE_ALPHAHASH":"",t.sheen?"#define USE_SHEEN":"",t.sheenColorMap?"#define USE_SHEEN_COLORMAP":"",t.sheenRoughnessMap?"#define USE_SHEEN_ROUGHNESSMAP":"",t.transmission?"#define USE_TRANSMISSION":"",t.transmissionMap?"#define USE_TRANSMISSIONMAP":"",t.thicknessMap?"#define USE_THICKNESSMAP":"",t.vertexTangents&&t.flatShading===!1?"#define USE_TANGENT":"",t.vertexColors||t.instancingColor?"#define USE_COLOR":"",t.vertexAlphas?"#define USE_COLOR_ALPHA":"",t.vertexUv1s?"#define USE_UV1":"",t.vertexUv2s?"#define USE_UV2":"",t.vertexUv3s?"#define USE_UV3":"",t.pointsUvs?"#define USE_POINTS_UV":"",t.gradientMap?"#define USE_GRADIENTMAP":"",t.flatShading?"#define FLAT_SHADED":"",t.doubleSided?"#define DOUBLE_SIDED":"",t.flipSided?"#define FLIP_SIDED":"",t.shadowMapEnabled?"#define USE_SHADOWMAP":"",t.shadowMapEnabled?"#define "+l:"",t.premultipliedAlpha?"#define PREMULTIPLIED_ALPHA":"",t.numLightProbes>0?"#define USE_LIGHT_PROBES":"",t.useLegacyLights?"#define LEGACY_LIGHTS":"",t.decodeVideoTexture?"#define DECODE_VIDEO_TEXTURE":"",t.logarithmicDepthBuffer?"#define USE_LOGDEPTHBUF":"",t.logarithmicDepthBuffer&&t.rendererExtensionFragDepth?"#define USE_LOGDEPTHBUF_EXT":"","uniform mat4 viewMatrix;","uniform vec3 cameraPosition;","uniform bool isOrthographic;",t.toneMapping!==kn?"#define TONE_MAPPING":"",t.toneMapping!==kn?ke.tonemapping_pars_fragment:"",t.toneMapping!==kn?Gg("toneMapping",t.toneMapping):"",t.dithering?"#define DITHERING":"",t.opaque?"#define OPAQUE":"",ke.colorspace_pars_fragment,Hg("linearToOutputTexel",t.outputColorSpace),t.useDepthPacking?"#define DEPTH_PACKING "+t.depthPacking:"",`
`].filter(ki).join(`
`)),s=ro(s),s=Nc(s,t),s=kc(s,t),o=ro(o),o=Nc(o,t),o=kc(o,t),s=Uc(s),o=Uc(o),t.isWebGL2&&t.isRawShaderMaterial!==!0&&(g=`#version 300 es
`,m=[x,"precision mediump sampler2DArray;","#define attribute in","#define varying out","#define texture2D texture"].join(`
`)+`
`+m,C=["precision mediump sampler2DArray;","#define varying in",t.glslVersion===rc?"":"layout(location = 0) out highp vec4 pc_fragColor;",t.glslVersion===rc?"":"#define gl_FragColor pc_fragColor","#define gl_FragDepthEXT gl_FragDepth","#define texture2D texture","#define textureCube texture","#define texture2DProj textureProj","#define texture2DLodEXT textureLod","#define texture2DProjLodEXT textureProjLod","#define textureCubeLodEXT textureLod","#define texture2DGradEXT textureGrad","#define texture2DProjGradEXT textureProjGrad","#define textureCubeGradEXT textureGrad"].join(`
`)+`
`+C);let _=g+m+s,R=g+C+o,A=Pc(r,r.VERTEX_SHADER,_),w=Pc(r,r.FRAGMENT_SHADER,R);r.attachShader(f,A),r.attachShader(f,w),t.index0AttributeName!==void 0?r.bindAttribLocation(f,0,t.index0AttributeName):t.morphTargets===!0&&r.bindAttribLocation(f,0,"position"),r.linkProgram(f);function I(G){if(i.debug.checkShaderErrors){let $=r.getProgramInfoLog(f).trim(),L=r.getShaderInfoLog(A).trim(),N=r.getShaderInfoLog(w).trim(),V=!0,Y=!0;if(r.getProgramParameter(f,r.LINK_STATUS)===!1)if(V=!1,typeof i.debug.onShaderError=="function")i.debug.onShaderError(r,f,A,w);else{let X=Fc(r,A,"vertex"),q=Fc(r,w,"fragment");console.error("THREE.WebGLProgram: Shader Error "+r.getError()+" - VALIDATE_STATUS "+r.getProgramParameter(f,r.VALIDATE_STATUS)+`

Program Info Log: `+$+`
`+X+`
`+q)}else $!==""?console.warn("THREE.WebGLProgram: Program Info Log:",$):(L===""||N==="")&&(Y=!1);Y&&(G.diagnostics={runnable:V,programLog:$,vertexShader:{log:L,prefix:m},fragmentShader:{log:N,prefix:C}})}r.deleteShader(A),r.deleteShader(w),S=new Hi(r,f),v=qg(r,f)}let S;this.getUniforms=function(){return S===void 0&&I(this),S};let v;this.getAttributes=function(){return v===void 0&&I(this),v};let P=t.rendererExtensionParallelShaderCompile===!1;return this.isReady=function(){return P===!1&&(P=r.getProgramParameter(f,Ng)),P},this.destroy=function(){n.releaseStatesOfProgram(this),r.deleteProgram(f),this.program=void 0},this.type=t.shaderType,this.name=t.shaderName,this.id=kg++,this.cacheKey=e,this.usedTimes=1,this.program=f,this.vertexShader=A,this.fragmentShader=w,this}var i0=0,ao=class{constructor(){this.shaderCache=new Map,this.materialCache=new Map}update(e){let t=e.vertexShader,n=e.fragmentShader,r=this._getShaderStage(t),a=this._getShaderStage(n),s=this._getShaderCacheForMaterial(e);return s.has(r)===!1&&(s.add(r),r.usedTimes++),s.has(a)===!1&&(s.add(a),a.usedTimes++),this}remove(e){let t=this.materialCache.get(e);for(let n of t)n.usedTimes--,n.usedTimes===0&&this.shaderCache.delete(n.code);return this.materialCache.delete(e),this}getVertexShaderID(e){return this._getShaderStage(e.vertexShader).id}getFragmentShaderID(e){return this._getShaderStage(e.fragmentShader).id}dispose(){this.shaderCache.clear(),this.materialCache.clear()}_getShaderCacheForMaterial(e){let t=this.materialCache,n=t.get(e);return n===void 0&&(n=new Set,t.set(e,n)),n}_getShaderStage(e){let t=this.shaderCache,n=t.get(e);return n===void 0&&(n=new so(e),t.set(e,n)),n}},so=class{constructor(e){this.id=i0++,this.code=e,this.usedTimes=0}};function r0(i,e,t,n,r,a,s){let o=new pr,l=new ao,c=[],d=r.isWebGL2,u=r.logarithmicDepthBuffer,h=r.vertexTextures,p=r.precision,x={MeshDepthMaterial:"depth",MeshDistanceMaterial:"distanceRGBA",MeshNormalMaterial:"normal",MeshBasicMaterial:"basic",MeshLambertMaterial:"lambert",MeshPhongMaterial:"phong",MeshToonMaterial:"toon",MeshStandardMaterial:"physical",MeshPhysicalMaterial:"physical",MeshMatcapMaterial:"matcap",LineBasicMaterial:"basic",LineDashedMaterial:"dashed",PointsMaterial:"points",ShadowMaterial:"shadow",SpriteMaterial:"sprite"};function y(S){return S===0?"uv":`uv${S}`}function f(S,v,P,G,$){let L=G.fog,N=$.geometry,V=S.isMeshStandardMaterial?G.environment:null,Y=(S.isMeshStandardMaterial?t:e).get(S.envMap||V),X=Y&&Y.mapping===Fa?Y.image.height:null,q=x[S.type];S.precision!==null&&(p=r.getMaxPrecision(S.precision),p!==S.precision&&console.warn("THREE.WebGLProgram.getParameters:",S.precision,"not supported, using",p,"instead."));let Q=N.morphAttributes.position||N.morphAttributes.normal||N.morphAttributes.color,ne=Q!==void 0?Q.length:0,he=0;N.morphAttributes.position!==void 0&&(he=1),N.morphAttributes.normal!==void 0&&(he=2),N.morphAttributes.color!==void 0&&(he=3);let W,K,ue,be;if(q){let Rt=un[q];W=Rt.vertexShader,K=Rt.fragmentShader}else W=S.vertexShader,K=S.fragmentShader,l.update(S),ue=l.getVertexShaderID(S),be=l.getFragmentShaderID(S);let ge=i.getRenderTarget(),Le=$.isInstancedMesh===!0,De=$.isBatchedMesh===!0,_e=!!S.map,We=!!S.matcap,k=!!Y,pt=!!S.aoMap,Ee=!!S.lightMap,Te=!!S.bumpMap,fe=!!S.normalMap,Qe=!!S.displacementMap,Ie=!!S.emissiveMap,M=!!S.metalnessMap,b=!!S.roughnessMap,U=S.anisotropy>0,te=S.clearcoat>0,Z=S.iridescence>0,ee=S.sheen>0,xe=S.transmission>0,de=U&&!!S.anisotropyMap,me=te&&!!S.clearcoatMap,Me=te&&!!S.clearcoatNormalMap,Fe=te&&!!S.clearcoatRoughnessMap,J=Z&&!!S.iridescenceMap,qe=Z&&!!S.iridescenceThicknessMap,T=ee&&!!S.sheenColorMap,j=ee&&!!S.sheenRoughnessMap,oe=!!S.specularMap,ie=!!S.specularColorMap,ye=!!S.specularIntensityMap,ze=xe&&!!S.transmissionMap,Xe=xe&&!!S.thicknessMap,Oe=!!S.gradientMap,se=!!S.alphaMap,B=S.alphaTest>0,re=!!S.alphaHash,ae=!!S.extensions,ve=!!N.attributes.uv1,Se=!!N.attributes.uv2,$e=!!N.attributes.uv3,Ye=kn;return S.toneMapped&&(ge===null||ge.isXRRenderTarget===!0)&&(Ye=i.toneMapping),{isWebGL2:d,shaderID:q,shaderType:S.type,shaderName:S.name,vertexShader:W,fragmentShader:K,defines:S.defines,customVertexShaderID:ue,customFragmentShaderID:be,isRawShaderMaterial:S.isRawShaderMaterial===!0,glslVersion:S.glslVersion,precision:p,batching:De,instancing:Le,instancingColor:Le&&$.instanceColor!==null,supportsVertexTextures:h,outputColorSpace:ge===null?i.outputColorSpace:ge.isXRRenderTarget===!0?ge.texture.colorSpace:sn,map:_e,matcap:We,envMap:k,envMapMode:k&&Y.mapping,envMapCubeUVHeight:X,aoMap:pt,lightMap:Ee,bumpMap:Te,normalMap:fe,displacementMap:h&&Qe,emissiveMap:Ie,normalMapObjectSpace:fe&&S.normalMapType===lp,normalMapTangentSpace:fe&&S.normalMapType===od,metalnessMap:M,roughnessMap:b,anisotropy:U,anisotropyMap:de,clearcoat:te,clearcoatMap:me,clearcoatNormalMap:Me,clearcoatRoughnessMap:Fe,iridescence:Z,iridescenceMap:J,iridescenceThicknessMap:qe,sheen:ee,sheenColorMap:T,sheenRoughnessMap:j,specularMap:oe,specularColorMap:ie,specularIntensityMap:ye,transmission:xe,transmissionMap:ze,thicknessMap:Xe,gradientMap:Oe,opaque:S.transparent===!1&&S.blending===Ui,alphaMap:se,alphaTest:B,alphaHash:re,combine:S.combine,mapUv:_e&&y(S.map.channel),aoMapUv:pt&&y(S.aoMap.channel),lightMapUv:Ee&&y(S.lightMap.channel),bumpMapUv:Te&&y(S.bumpMap.channel),normalMapUv:fe&&y(S.normalMap.channel),displacementMapUv:Qe&&y(S.displacementMap.channel),emissiveMapUv:Ie&&y(S.emissiveMap.channel),metalnessMapUv:M&&y(S.metalnessMap.channel),roughnessMapUv:b&&y(S.roughnessMap.channel),anisotropyMapUv:de&&y(S.anisotropyMap.channel),clearcoatMapUv:me&&y(S.clearcoatMap.channel),clearcoatNormalMapUv:Me&&y(S.clearcoatNormalMap.channel),clearcoatRoughnessMapUv:Fe&&y(S.clearcoatRoughnessMap.channel),iridescenceMapUv:J&&y(S.iridescenceMap.channel),iridescenceThicknessMapUv:qe&&y(S.iridescenceThicknessMap.channel),sheenColorMapUv:T&&y(S.sheenColorMap.channel),sheenRoughnessMapUv:j&&y(S.sheenRoughnessMap.channel),specularMapUv:oe&&y(S.specularMap.channel),specularColorMapUv:ie&&y(S.specularColorMap.channel),specularIntensityMapUv:ye&&y(S.specularIntensityMap.channel),transmissionMapUv:ze&&y(S.transmissionMap.channel),thicknessMapUv:Xe&&y(S.thicknessMap.channel),alphaMapUv:se&&y(S.alphaMap.channel),vertexTangents:!!N.attributes.tangent&&(fe||U),vertexColors:S.vertexColors,vertexAlphas:S.vertexColors===!0&&!!N.attributes.color&&N.attributes.color.itemSize===4,vertexUv1s:ve,vertexUv2s:Se,vertexUv3s:$e,pointsUvs:$.isPoints===!0&&!!N.attributes.uv&&(_e||se),fog:!!L,useFog:S.fog===!0,fogExp2:L&&L.isFogExp2,flatShading:S.flatShading===!0,sizeAttenuation:S.sizeAttenuation===!0,logarithmicDepthBuffer:u,skinning:$.isSkinnedMesh===!0,morphTargets:N.morphAttributes.position!==void 0,morphNormals:N.morphAttributes.normal!==void 0,morphColors:N.morphAttributes.color!==void 0,morphTargetsCount:ne,morphTextureStride:he,numDirLights:v.directional.length,numPointLights:v.point.length,numSpotLights:v.spot.length,numSpotLightMaps:v.spotLightMap.length,numRectAreaLights:v.rectArea.length,numHemiLights:v.hemi.length,numDirLightShadows:v.directionalShadowMap.length,numPointLightShadows:v.pointShadowMap.length,numSpotLightShadows:v.spotShadowMap.length,numSpotLightShadowsWithMaps:v.numSpotLightShadowsWithMaps,numLightProbes:v.numLightProbes,numClippingPlanes:s.numPlanes,numClipIntersection:s.numIntersection,dithering:S.dithering,shadowMapEnabled:i.shadowMap.enabled&&P.length>0,shadowMapType:i.shadowMap.type,toneMapping:Ye,useLegacyLights:i._useLegacyLights,decodeVideoTexture:_e&&S.map.isVideoTexture===!0&&je.getTransfer(S.map.colorSpace)===et,premultipliedAlpha:S.premultipliedAlpha,doubleSided:S.side===Ut,flipSided:S.side===Ht,useDepthPacking:S.depthPacking>=0,depthPacking:S.depthPacking||0,index0AttributeName:S.index0AttributeName,extensionDerivatives:ae&&S.extensions.derivatives===!0,extensionFragDepth:ae&&S.extensions.fragDepth===!0,extensionDrawBuffers:ae&&S.extensions.drawBuffers===!0,extensionShaderTextureLOD:ae&&S.extensions.shaderTextureLOD===!0,extensionClipCullDistance:ae&&S.extensions.clipCullDistance&&n.has("WEBGL_clip_cull_distance"),rendererExtensionFragDepth:d||n.has("EXT_frag_depth"),rendererExtensionDrawBuffers:d||n.has("WEBGL_draw_buffers"),rendererExtensionShaderTextureLod:d||n.has("EXT_shader_texture_lod"),rendererExtensionParallelShaderCompile:n.has("KHR_parallel_shader_compile"),customProgramCacheKey:S.customProgramCacheKey()}}function m(S){let v=[];if(S.shaderID?v.push(S.shaderID):(v.push(S.customVertexShaderID),v.push(S.customFragmentShaderID)),S.defines!==void 0)for(let P in S.defines)v.push(P),v.push(S.defines[P]);return S.isRawShaderMaterial===!1&&(C(v,S),g(v,S),v.push(i.outputColorSpace)),v.push(S.customProgramCacheKey),v.join()}function C(S,v){S.push(v.precision),S.push(v.outputColorSpace),S.push(v.envMapMode),S.push(v.envMapCubeUVHeight),S.push(v.mapUv),S.push(v.alphaMapUv),S.push(v.lightMapUv),S.push(v.aoMapUv),S.push(v.bumpMapUv),S.push(v.normalMapUv),S.push(v.displacementMapUv),S.push(v.emissiveMapUv),S.push(v.metalnessMapUv),S.push(v.roughnessMapUv),S.push(v.anisotropyMapUv),S.push(v.clearcoatMapUv),S.push(v.clearcoatNormalMapUv),S.push(v.clearcoatRoughnessMapUv),S.push(v.iridescenceMapUv),S.push(v.iridescenceThicknessMapUv),S.push(v.sheenColorMapUv),S.push(v.sheenRoughnessMapUv),S.push(v.specularMapUv),S.push(v.specularColorMapUv),S.push(v.specularIntensityMapUv),S.push(v.transmissionMapUv),S.push(v.thicknessMapUv),S.push(v.combine),S.push(v.fogExp2),S.push(v.sizeAttenuation),S.push(v.morphTargetsCount),S.push(v.morphAttributeCount),S.push(v.numDirLights),S.push(v.numPointLights),S.push(v.numSpotLights),S.push(v.numSpotLightMaps),S.push(v.numHemiLights),S.push(v.numRectAreaLights),S.push(v.numDirLightShadows),S.push(v.numPointLightShadows),S.push(v.numSpotLightShadows),S.push(v.numSpotLightShadowsWithMaps),S.push(v.numLightProbes),S.push(v.shadowMapType),S.push(v.toneMapping),S.push(v.numClippingPlanes),S.push(v.numClipIntersection),S.push(v.depthPacking)}function g(S,v){o.disableAll(),v.isWebGL2&&o.enable(0),v.supportsVertexTextures&&o.enable(1),v.instancing&&o.enable(2),v.instancingColor&&o.enable(3),v.matcap&&o.enable(4),v.envMap&&o.enable(5),v.normalMapObjectSpace&&o.enable(6),v.normalMapTangentSpace&&o.enable(7),v.clearcoat&&o.enable(8),v.iridescence&&o.enable(9),v.alphaTest&&o.enable(10),v.vertexColors&&o.enable(11),v.vertexAlphas&&o.enable(12),v.vertexUv1s&&o.enable(13),v.vertexUv2s&&o.enable(14),v.vertexUv3s&&o.enable(15),v.vertexTangents&&o.enable(16),v.anisotropy&&o.enable(17),v.alphaHash&&o.enable(18),v.batching&&o.enable(19),S.push(o.mask),o.disableAll(),v.fog&&o.enable(0),v.useFog&&o.enable(1),v.flatShading&&o.enable(2),v.logarithmicDepthBuffer&&o.enable(3),v.skinning&&o.enable(4),v.morphTargets&&o.enable(5),v.morphNormals&&o.enable(6),v.morphColors&&o.enable(7),v.premultipliedAlpha&&o.enable(8),v.shadowMapEnabled&&o.enable(9),v.useLegacyLights&&o.enable(10),v.doubleSided&&o.enable(11),v.flipSided&&o.enable(12),v.useDepthPacking&&o.enable(13),v.dithering&&o.enable(14),v.transmission&&o.enable(15),v.sheen&&o.enable(16),v.opaque&&o.enable(17),v.pointsUvs&&o.enable(18),v.decodeVideoTexture&&o.enable(19),S.push(o.mask)}function _(S){let v=x[S.type],P;if(v){let G=un[v];P=Xp.clone(G.uniforms)}else P=S.uniforms;return P}function R(S,v){let P;for(let G=0,$=c.length;G<$;G++){let L=c[G];if(L.cacheKey===v){P=L,++P.usedTimes;break}}return P===void 0&&(P=new n0(i,v,S,a),c.push(P)),P}function A(S){if(--S.usedTimes===0){let v=c.indexOf(S);c[v]=c[c.length-1],c.pop(),S.destroy()}}function w(S){l.remove(S)}function I(){l.dispose()}return{getParameters:f,getProgramCacheKey:m,getUniforms:_,acquireProgram:R,releaseProgram:A,releaseShaderCache:w,programs:c,dispose:I}}function a0(){let i=new WeakMap;function e(a){let s=i.get(a);return s===void 0&&(s={},i.set(a,s)),s}function t(a){i.delete(a)}function n(a,s,o){i.get(a)[s]=o}function r(){i=new WeakMap}return{get:e,remove:t,update:n,dispose:r}}function s0(i,e){return i.groupOrder!==e.groupOrder?i.groupOrder-e.groupOrder:i.renderOrder!==e.renderOrder?i.renderOrder-e.renderOrder:i.material.id!==e.material.id?i.material.id-e.material.id:i.z!==e.z?i.z-e.z:i.id-e.id}function Hc(i,e){return i.groupOrder!==e.groupOrder?i.groupOrder-e.groupOrder:i.renderOrder!==e.renderOrder?i.renderOrder-e.renderOrder:i.z!==e.z?e.z-i.z:i.id-e.id}function Gc(){let i=[],e=0,t=[],n=[],r=[];function a(){e=0,t.length=0,n.length=0,r.length=0}function s(u,h,p,x,y,f){let m=i[e];return m===void 0?(m={id:u.id,object:u,geometry:h,material:p,groupOrder:x,renderOrder:u.renderOrder,z:y,group:f},i[e]=m):(m.id=u.id,m.object=u,m.geometry=h,m.material=p,m.groupOrder=x,m.renderOrder=u.renderOrder,m.z=y,m.group=f),e++,m}function o(u,h,p,x,y,f){let m=s(u,h,p,x,y,f);p.transmission>0?n.push(m):p.transparent===!0?r.push(m):t.push(m)}function l(u,h,p,x,y,f){let m=s(u,h,p,x,y,f);p.transmission>0?n.unshift(m):p.transparent===!0?r.unshift(m):t.unshift(m)}function c(u,h){t.length>1&&t.sort(u||s0),n.length>1&&n.sort(h||Hc),r.length>1&&r.sort(h||Hc)}function d(){for(let u=e,h=i.length;u<h;u++){let p=i[u];if(p.id===null)break;p.id=null,p.object=null,p.geometry=null,p.material=null,p.group=null}}return{opaque:t,transmissive:n,transparent:r,init:a,push:o,unshift:l,finish:d,sort:c}}function o0(){let i=new WeakMap;function e(n,r){let a=i.get(n),s;return a===void 0?(s=new Gc,i.set(n,[s])):r>=a.length?(s=new Gc,a.push(s)):s=a[r],s}function t(){i=new WeakMap}return{get:e,dispose:t}}function l0(){let i={};return{get:function(e){if(i[e.id]!==void 0)return i[e.id];let t;switch(e.type){case"DirectionalLight":t={direction:new D,color:new Ge};break;case"SpotLight":t={position:new D,direction:new D,color:new Ge,distance:0,coneCos:0,penumbraCos:0,decay:0};break;case"PointLight":t={position:new D,color:new Ge,distance:0,decay:0};break;case"HemisphereLight":t={direction:new D,skyColor:new Ge,groundColor:new Ge};break;case"RectAreaLight":t={color:new Ge,position:new D,halfWidth:new D,halfHeight:new D};break}return i[e.id]=t,t}}}function c0(){let i={};return{get:function(e){if(i[e.id]!==void 0)return i[e.id];let t;switch(e.type){case"DirectionalLight":t={shadowBias:0,shadowNormalBias:0,shadowRadius:1,shadowMapSize:new Ae};break;case"SpotLight":t={shadowBias:0,shadowNormalBias:0,shadowRadius:1,shadowMapSize:new Ae};break;case"PointLight":t={shadowBias:0,shadowNormalBias:0,shadowRadius:1,shadowMapSize:new Ae,shadowCameraNear:1,shadowCameraFar:1e3};break}return i[e.id]=t,t}}}var d0=0;function u0(i,e){return(e.castShadow?2:0)-(i.castShadow?2:0)+(e.map?1:0)-(i.map?1:0)}function h0(i,e){let t=new l0,n=c0(),r={version:0,hash:{directionalLength:-1,pointLength:-1,spotLength:-1,rectAreaLength:-1,hemiLength:-1,numDirectionalShadows:-1,numPointShadows:-1,numSpotShadows:-1,numSpotMaps:-1,numLightProbes:-1},ambient:[0,0,0],probe:[],directional:[],directionalShadow:[],directionalShadowMap:[],directionalShadowMatrix:[],spot:[],spotLightMap:[],spotShadow:[],spotShadowMap:[],spotLightMatrix:[],rectArea:[],rectAreaLTC1:null,rectAreaLTC2:null,point:[],pointShadow:[],pointShadowMap:[],pointShadowMatrix:[],hemi:[],numSpotLightShadowsWithMaps:0,numLightProbes:0};for(let d=0;d<9;d++)r.probe.push(new D);let a=new D,s=new Ke,o=new Ke;function l(d,u){let h=0,p=0,x=0;for(let G=0;G<9;G++)r.probe[G].set(0,0,0);let y=0,f=0,m=0,C=0,g=0,_=0,R=0,A=0,w=0,I=0,S=0;d.sort(u0);let v=u===!0?Math.PI:1;for(let G=0,$=d.length;G<$;G++){let L=d[G],N=L.color,V=L.intensity,Y=L.distance,X=L.shadow&&L.shadow.map?L.shadow.map.texture:null;if(L.isAmbientLight)h+=N.r*V*v,p+=N.g*V*v,x+=N.b*V*v;else if(L.isLightProbe){for(let q=0;q<9;q++)r.probe[q].addScaledVector(L.sh.coefficients[q],V);S++}else if(L.isDirectionalLight){let q=t.get(L);if(q.color.copy(L.color).multiplyScalar(L.intensity*v),L.castShadow){let Q=L.shadow,ne=n.get(L);ne.shadowBias=Q.bias,ne.shadowNormalBias=Q.normalBias,ne.shadowRadius=Q.radius,ne.shadowMapSize=Q.mapSize,r.directionalShadow[y]=ne,r.directionalShadowMap[y]=X,r.directionalShadowMatrix[y]=L.shadow.matrix,_++}r.directional[y]=q,y++}else if(L.isSpotLight){let q=t.get(L);q.position.setFromMatrixPosition(L.matrixWorld),q.color.copy(N).multiplyScalar(V*v),q.distance=Y,q.coneCos=Math.cos(L.angle),q.penumbraCos=Math.cos(L.angle*(1-L.penumbra)),q.decay=L.decay,r.spot[m]=q;let Q=L.shadow;if(L.map&&(r.spotLightMap[w]=L.map,w++,Q.updateMatrices(L),L.castShadow&&I++),r.spotLightMatrix[m]=Q.matrix,L.castShadow){let ne=n.get(L);ne.shadowBias=Q.bias,ne.shadowNormalBias=Q.normalBias,ne.shadowRadius=Q.radius,ne.shadowMapSize=Q.mapSize,r.spotShadow[m]=ne,r.spotShadowMap[m]=X,A++}m++}else if(L.isRectAreaLight){let q=t.get(L);q.color.copy(N).multiplyScalar(V),q.halfWidth.set(L.width*.5,0,0),q.halfHeight.set(0,L.height*.5,0),r.rectArea[C]=q,C++}else if(L.isPointLight){let q=t.get(L);if(q.color.copy(L.color).multiplyScalar(L.intensity*v),q.distance=L.distance,q.decay=L.decay,L.castShadow){let Q=L.shadow,ne=n.get(L);ne.shadowBias=Q.bias,ne.shadowNormalBias=Q.normalBias,ne.shadowRadius=Q.radius,ne.shadowMapSize=Q.mapSize,ne.shadowCameraNear=Q.camera.near,ne.shadowCameraFar=Q.camera.far,r.pointShadow[f]=ne,r.pointShadowMap[f]=X,r.pointShadowMatrix[f]=L.shadow.matrix,R++}r.point[f]=q,f++}else if(L.isHemisphereLight){let q=t.get(L);q.skyColor.copy(L.color).multiplyScalar(V*v),q.groundColor.copy(L.groundColor).multiplyScalar(V*v),r.hemi[g]=q,g++}}C>0&&(e.isWebGL2?i.has("OES_texture_float_linear")===!0?(r.rectAreaLTC1=ce.LTC_FLOAT_1,r.rectAreaLTC2=ce.LTC_FLOAT_2):(r.rectAreaLTC1=ce.LTC_HALF_1,r.rectAreaLTC2=ce.LTC_HALF_2):i.has("OES_texture_float_linear")===!0?(r.rectAreaLTC1=ce.LTC_FLOAT_1,r.rectAreaLTC2=ce.LTC_FLOAT_2):i.has("OES_texture_half_float_linear")===!0?(r.rectAreaLTC1=ce.LTC_HALF_1,r.rectAreaLTC2=ce.LTC_HALF_2):console.error("THREE.WebGLRenderer: Unable to use RectAreaLight. Missing WebGL extensions.")),r.ambient[0]=h,r.ambient[1]=p,r.ambient[2]=x;let P=r.hash;(P.directionalLength!==y||P.pointLength!==f||P.spotLength!==m||P.rectAreaLength!==C||P.hemiLength!==g||P.numDirectionalShadows!==_||P.numPointShadows!==R||P.numSpotShadows!==A||P.numSpotMaps!==w||P.numLightProbes!==S)&&(r.directional.length=y,r.spot.length=m,r.rectArea.length=C,r.point.length=f,r.hemi.length=g,r.directionalShadow.length=_,r.directionalShadowMap.length=_,r.pointShadow.length=R,r.pointShadowMap.length=R,r.spotShadow.length=A,r.spotShadowMap.length=A,r.directionalShadowMatrix.length=_,r.pointShadowMatrix.length=R,r.spotLightMatrix.length=A+w-I,r.spotLightMap.length=w,r.numSpotLightShadowsWithMaps=I,r.numLightProbes=S,P.directionalLength=y,P.pointLength=f,P.spotLength=m,P.rectAreaLength=C,P.hemiLength=g,P.numDirectionalShadows=_,P.numPointShadows=R,P.numSpotShadows=A,P.numSpotMaps=w,P.numLightProbes=S,r.version=d0++)}function c(d,u){let h=0,p=0,x=0,y=0,f=0,m=u.matrixWorldInverse;for(let C=0,g=d.length;C<g;C++){let _=d[C];if(_.isDirectionalLight){let R=r.directional[h];R.direction.setFromMatrixPosition(_.matrixWorld),a.setFromMatrixPosition(_.target.matrixWorld),R.direction.sub(a),R.direction.transformDirection(m),h++}else if(_.isSpotLight){let R=r.spot[x];R.position.setFromMatrixPosition(_.matrixWorld),R.position.applyMatrix4(m),R.direction.setFromMatrixPosition(_.matrixWorld),a.setFromMatrixPosition(_.target.matrixWorld),R.direction.sub(a),R.direction.transformDirection(m),x++}else if(_.isRectAreaLight){let R=r.rectArea[y];R.position.setFromMatrixPosition(_.matrixWorld),R.position.applyMatrix4(m),o.identity(),s.copy(_.matrixWorld),s.premultiply(m),o.extractRotation(s),R.halfWidth.set(_.width*.5,0,0),R.halfHeight.set(0,_.height*.5,0),R.halfWidth.applyMatrix4(o),R.halfHeight.applyMatrix4(o),y++}else if(_.isPointLight){let R=r.point[p];R.position.setFromMatrixPosition(_.matrixWorld),R.position.applyMatrix4(m),p++}else if(_.isHemisphereLight){let R=r.hemi[f];R.direction.setFromMatrixPosition(_.matrixWorld),R.direction.transformDirection(m),f++}}}return{setup:l,setupView:c,state:r}}function zc(i,e){let t=new h0(i,e),n=[],r=[];function a(){n.length=0,r.length=0}function s(u){n.push(u)}function o(u){r.push(u)}function l(u){t.setup(n,u)}function c(u){t.setupView(n,u)}return{init:a,state:{lightsArray:n,shadowsArray:r,lights:t},setupLights:l,setupLightsView:c,pushLight:s,pushShadow:o}}function p0(i,e){let t=new WeakMap;function n(a,s=0){let o=t.get(a),l;return o===void 0?(l=new zc(i,e),t.set(a,[l])):s>=o.length?(l=new zc(i,e),o.push(l)):l=o[s],l}function r(){t=new WeakMap}return{get:n,dispose:r}}var oo=class extends Hn{constructor(e){super(),this.isMeshDepthMaterial=!0,this.type="MeshDepthMaterial",this.depthPacking=sp,this.map=null,this.alphaMap=null,this.displacementMap=null,this.displacementScale=1,this.displacementBias=0,this.wireframe=!1,this.wireframeLinewidth=1,this.setValues(e)}copy(e){return super.copy(e),this.depthPacking=e.depthPacking,this.map=e.map,this.alphaMap=e.alphaMap,this.displacementMap=e.displacementMap,this.displacementScale=e.displacementScale,this.displacementBias=e.displacementBias,this.wireframe=e.wireframe,this.wireframeLinewidth=e.wireframeLinewidth,this}},lo=class extends Hn{constructor(e){super(),this.isMeshDistanceMaterial=!0,this.type="MeshDistanceMaterial",this.map=null,this.alphaMap=null,this.displacementMap=null,this.displacementScale=1,this.displacementBias=0,this.setValues(e)}copy(e){return super.copy(e),this.map=e.map,this.alphaMap=e.alphaMap,this.displacementMap=e.displacementMap,this.displacementScale=e.displacementScale,this.displacementBias=e.displacementBias,this}},m0=`void main() {
	gl_Position = vec4( position, 1.0 );
}`,f0=`uniform sampler2D shadow_pass;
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
}`;function x0(i,e,t){let n=new fr,r=new Ae,a=new Ae,s=new bt,o=new oo({depthPacking:op}),l=new lo,c={},d=t.maxTextureSize,u={[Un]:Ht,[Ht]:Un,[Ut]:Ut},h=new ln({defines:{VSM_SAMPLES:8},uniforms:{shadow_pass:{value:null},resolution:{value:new Ae},radius:{value:4}},vertexShader:m0,fragmentShader:f0}),p=h.clone();p.defines.HORIZONTAL_PASS=1;let x=new wt;x.setAttribute("position",new rt(new Float32Array([-1,-1,.5,3,-1,.5,-1,3,.5]),3));let y=new tt(x,h),f=this;this.enabled=!1,this.autoUpdate=!0,this.needsUpdate=!1,this.type=Jc;let m=this.type;this.render=function(A,w,I){if(f.enabled===!1||f.autoUpdate===!1&&f.needsUpdate===!1||A.length===0)return;let S=i.getRenderTarget(),v=i.getActiveCubeFace(),P=i.getActiveMipmapLevel(),G=i.state;G.setBlending(Nn),G.buffers.color.setClear(1,1,1,1),G.buffers.depth.setTest(!0),G.setScissorTest(!1);let $=m!==En&&this.type===En,L=m===En&&this.type!==En;for(let N=0,V=A.length;N<V;N++){let Y=A[N],X=Y.shadow;if(X===void 0){console.warn("THREE.WebGLShadowMap:",Y,"has no shadow.");continue}if(X.autoUpdate===!1&&X.needsUpdate===!1)continue;r.copy(X.mapSize);let q=X.getFrameExtents();if(r.multiply(q),a.copy(X.mapSize),(r.x>d||r.y>d)&&(r.x>d&&(a.x=Math.floor(d/q.x),r.x=a.x*q.x,X.mapSize.x=a.x),r.y>d&&(a.y=Math.floor(d/q.y),r.y=a.y*q.y,X.mapSize.y=a.y)),X.map===null||$===!0||L===!0){let ne=this.type!==En?{minFilter:lt,magFilter:lt}:{};X.map!==null&&X.map.dispose(),X.map=new on(r.x,r.y,ne),X.map.texture.name=Y.name+".shadowMap",X.camera.updateProjectionMatrix()}i.setRenderTarget(X.map),i.clear();let Q=X.getViewportCount();for(let ne=0;ne<Q;ne++){let he=X.getViewport(ne);s.set(a.x*he.x,a.y*he.y,a.x*he.z,a.y*he.w),G.viewport(s),X.updateMatrices(Y,ne),n=X.getFrustum(),_(w,I,X.camera,Y,this.type)}X.isPointLightShadow!==!0&&this.type===En&&C(X,I),X.needsUpdate=!1}m=this.type,f.needsUpdate=!1,i.setRenderTarget(S,v,P)};function C(A,w){let I=e.update(y);h.defines.VSM_SAMPLES!==A.blurSamples&&(h.defines.VSM_SAMPLES=A.blurSamples,p.defines.VSM_SAMPLES=A.blurSamples,h.needsUpdate=!0,p.needsUpdate=!0),A.mapPass===null&&(A.mapPass=new on(r.x,r.y)),h.uniforms.shadow_pass.value=A.map.texture,h.uniforms.resolution.value=A.mapSize,h.uniforms.radius.value=A.radius,i.setRenderTarget(A.mapPass),i.clear(),i.renderBufferDirect(w,null,I,h,y,null),p.uniforms.shadow_pass.value=A.mapPass.texture,p.uniforms.resolution.value=A.mapSize,p.uniforms.radius.value=A.radius,i.setRenderTarget(A.map),i.clear(),i.renderBufferDirect(w,null,I,p,y,null)}function g(A,w,I,S){let v=null,P=I.isPointLight===!0?A.customDistanceMaterial:A.customDepthMaterial;if(P!==void 0)v=P;else if(v=I.isPointLight===!0?l:o,i.localClippingEnabled&&w.clipShadows===!0&&Array.isArray(w.clippingPlanes)&&w.clippingPlanes.length!==0||w.displacementMap&&w.displacementScale!==0||w.alphaMap&&w.alphaTest>0||w.map&&w.alphaTest>0){let G=v.uuid,$=w.uuid,L=c[G];L===void 0&&(L={},c[G]=L);let N=L[$];N===void 0&&(N=v.clone(),L[$]=N,w.addEventListener("dispose",R)),v=N}if(v.visible=w.visible,v.wireframe=w.wireframe,S===En?v.side=w.shadowSide!==null?w.shadowSide:w.side:v.side=w.shadowSide!==null?w.shadowSide:u[w.side],v.alphaMap=w.alphaMap,v.alphaTest=w.alphaTest,v.map=w.map,v.clipShadows=w.clipShadows,v.clippingPlanes=w.clippingPlanes,v.clipIntersection=w.clipIntersection,v.displacementMap=w.displacementMap,v.displacementScale=w.displacementScale,v.displacementBias=w.displacementBias,v.wireframeLinewidth=w.wireframeLinewidth,v.linewidth=w.linewidth,I.isPointLight===!0&&v.isMeshDistanceMaterial===!0){let G=i.properties.get(v);G.light=I}return v}function _(A,w,I,S,v){if(A.visible===!1)return;if(A.layers.test(w.layers)&&(A.isMesh||A.isLine||A.isPoints)&&(A.castShadow||A.receiveShadow&&v===En)&&(!A.frustumCulled||n.intersectsObject(A))){A.modelViewMatrix.multiplyMatrices(I.matrixWorldInverse,A.matrixWorld);let $=e.update(A),L=A.material;if(Array.isArray(L)){let N=$.groups;for(let V=0,Y=N.length;V<Y;V++){let X=N[V],q=L[X.materialIndex];if(q&&q.visible){let Q=g(A,q,S,v);A.onBeforeShadow(i,A,w,I,$,Q,X),i.renderBufferDirect(I,null,$,Q,A,X),A.onAfterShadow(i,A,w,I,$,Q,X)}}}else if(L.visible){let N=g(A,L,S,v);A.onBeforeShadow(i,A,w,I,$,N,null),i.renderBufferDirect(I,null,$,N,A,null),A.onAfterShadow(i,A,w,I,$,N,null)}}let G=A.children;for(let $=0,L=G.length;$<L;$++)_(G[$],w,I,S,v)}function R(A){A.target.removeEventListener("dispose",R);for(let I in c){let S=c[I],v=A.target.uuid;v in S&&(S[v].dispose(),delete S[v])}}}function g0(i,e,t){let n=t.isWebGL2;function r(){let B=!1,re=new bt,ae=null,ve=new bt(0,0,0,0);return{setMask:function(Se){ae!==Se&&!B&&(i.colorMask(Se,Se,Se,Se),ae=Se)},setLocked:function(Se){B=Se},setClear:function(Se,$e,Ye,mt,Rt){Rt===!0&&(Se*=mt,$e*=mt,Ye*=mt),re.set(Se,$e,Ye,mt),ve.equals(re)===!1&&(i.clearColor(Se,$e,Ye,mt),ve.copy(re))},reset:function(){B=!1,ae=null,ve.set(-1,0,0,0)}}}function a(){let B=!1,re=null,ae=null,ve=null;return{setTest:function(Se){Se?De(i.DEPTH_TEST):_e(i.DEPTH_TEST)},setMask:function(Se){re!==Se&&!B&&(i.depthMask(Se),re=Se)},setFunc:function(Se){if(ae!==Se){switch(Se){case kh:i.depthFunc(i.NEVER);break;case Uh:i.depthFunc(i.ALWAYS);break;case Oh:i.depthFunc(i.LESS);break;case oa:i.depthFunc(i.LEQUAL);break;case Hh:i.depthFunc(i.EQUAL);break;case Gh:i.depthFunc(i.GEQUAL);break;case zh:i.depthFunc(i.GREATER);break;case Vh:i.depthFunc(i.NOTEQUAL);break;default:i.depthFunc(i.LEQUAL)}ae=Se}},setLocked:function(Se){B=Se},setClear:function(Se){ve!==Se&&(i.clearDepth(Se),ve=Se)},reset:function(){B=!1,re=null,ae=null,ve=null}}}function s(){let B=!1,re=null,ae=null,ve=null,Se=null,$e=null,Ye=null,mt=null,Rt=null;return{setTest:function(Ze){B||(Ze?De(i.STENCIL_TEST):_e(i.STENCIL_TEST))},setMask:function(Ze){re!==Ze&&!B&&(i.stencilMask(Ze),re=Ze)},setFunc:function(Ze,Bt,dn){(ae!==Ze||ve!==Bt||Se!==dn)&&(i.stencilFunc(Ze,Bt,dn),ae=Ze,ve=Bt,Se=dn)},setOp:function(Ze,Bt,dn){($e!==Ze||Ye!==Bt||mt!==dn)&&(i.stencilOp(Ze,Bt,dn),$e=Ze,Ye=Bt,mt=dn)},setLocked:function(Ze){B=Ze},setClear:function(Ze){Rt!==Ze&&(i.clearStencil(Ze),Rt=Ze)},reset:function(){B=!1,re=null,ae=null,ve=null,Se=null,$e=null,Ye=null,mt=null,Rt=null}}}let o=new r,l=new a,c=new s,d=new WeakMap,u=new WeakMap,h={},p={},x=new WeakMap,y=[],f=null,m=!1,C=null,g=null,_=null,R=null,A=null,w=null,I=null,S=new Ge(0,0,0),v=0,P=!1,G=null,$=null,L=null,N=null,V=null,Y=i.getParameter(i.MAX_COMBINED_TEXTURE_IMAGE_UNITS),X=!1,q=0,Q=i.getParameter(i.VERSION);Q.indexOf("WebGL")!==-1?(q=parseFloat(/^WebGL (\d)/.exec(Q)[1]),X=q>=1):Q.indexOf("OpenGL ES")!==-1&&(q=parseFloat(/^OpenGL ES (\d)/.exec(Q)[1]),X=q>=2);let ne=null,he={},W=i.getParameter(i.SCISSOR_BOX),K=i.getParameter(i.VIEWPORT),ue=new bt().fromArray(W),be=new bt().fromArray(K);function ge(B,re,ae,ve){let Se=new Uint8Array(4),$e=i.createTexture();i.bindTexture(B,$e),i.texParameteri(B,i.TEXTURE_MIN_FILTER,i.NEAREST),i.texParameteri(B,i.TEXTURE_MAG_FILTER,i.NEAREST);for(let Ye=0;Ye<ae;Ye++)n&&(B===i.TEXTURE_3D||B===i.TEXTURE_2D_ARRAY)?i.texImage3D(re,0,i.RGBA,1,1,ve,0,i.RGBA,i.UNSIGNED_BYTE,Se):i.texImage2D(re+Ye,0,i.RGBA,1,1,0,i.RGBA,i.UNSIGNED_BYTE,Se);return $e}let Le={};Le[i.TEXTURE_2D]=ge(i.TEXTURE_2D,i.TEXTURE_2D,1),Le[i.TEXTURE_CUBE_MAP]=ge(i.TEXTURE_CUBE_MAP,i.TEXTURE_CUBE_MAP_POSITIVE_X,6),n&&(Le[i.TEXTURE_2D_ARRAY]=ge(i.TEXTURE_2D_ARRAY,i.TEXTURE_2D_ARRAY,1,1),Le[i.TEXTURE_3D]=ge(i.TEXTURE_3D,i.TEXTURE_3D,1,1)),o.setClear(0,0,0,1),l.setClear(1),c.setClear(0),De(i.DEPTH_TEST),l.setFunc(oa),Ie(!1),M(El),De(i.CULL_FACE),fe(Nn);function De(B){h[B]!==!0&&(i.enable(B),h[B]=!0)}function _e(B){h[B]!==!1&&(i.disable(B),h[B]=!1)}function We(B,re){return p[B]!==re?(i.bindFramebuffer(B,re),p[B]=re,n&&(B===i.DRAW_FRAMEBUFFER&&(p[i.FRAMEBUFFER]=re),B===i.FRAMEBUFFER&&(p[i.DRAW_FRAMEBUFFER]=re)),!0):!1}function k(B,re){let ae=y,ve=!1;if(B)if(ae=x.get(re),ae===void 0&&(ae=[],x.set(re,ae)),B.isWebGLMultipleRenderTargets){let Se=B.texture;if(ae.length!==Se.length||ae[0]!==i.COLOR_ATTACHMENT0){for(let $e=0,Ye=Se.length;$e<Ye;$e++)ae[$e]=i.COLOR_ATTACHMENT0+$e;ae.length=Se.length,ve=!0}}else ae[0]!==i.COLOR_ATTACHMENT0&&(ae[0]=i.COLOR_ATTACHMENT0,ve=!0);else ae[0]!==i.BACK&&(ae[0]=i.BACK,ve=!0);ve&&(t.isWebGL2?i.drawBuffers(ae):e.get("WEBGL_draw_buffers").drawBuffersWEBGL(ae))}function pt(B){return f!==B?(i.useProgram(B),f=B,!0):!1}let Ee={[Qn]:i.FUNC_ADD,[Eh]:i.FUNC_SUBTRACT,[vh]:i.FUNC_REVERSE_SUBTRACT};if(n)Ee[Ml]=i.MIN,Ee[wl]=i.MAX;else{let B=e.get("EXT_blend_minmax");B!==null&&(Ee[Ml]=B.MIN_EXT,Ee[wl]=B.MAX_EXT)}let Te={[_h]:i.ZERO,[Mh]:i.ONE,[wh]:i.SRC_COLOR,[Ws]:i.SRC_ALPHA,[Dh]:i.SRC_ALPHA_SATURATE,[Bh]:i.DST_COLOR,[Th]:i.DST_ALPHA,[Ah]:i.ONE_MINUS_SRC_COLOR,[qs]:i.ONE_MINUS_SRC_ALPHA,[Lh]:i.ONE_MINUS_DST_COLOR,[Rh]:i.ONE_MINUS_DST_ALPHA,[Ih]:i.CONSTANT_COLOR,[Ph]:i.ONE_MINUS_CONSTANT_COLOR,[Fh]:i.CONSTANT_ALPHA,[Nh]:i.ONE_MINUS_CONSTANT_ALPHA};function fe(B,re,ae,ve,Se,$e,Ye,mt,Rt,Ze){if(B===Nn){m===!0&&(_e(i.BLEND),m=!1);return}if(m===!1&&(De(i.BLEND),m=!0),B!==Ch){if(B!==C||Ze!==P){if((g!==Qn||A!==Qn)&&(i.blendEquation(i.FUNC_ADD),g=Qn,A=Qn),Ze)switch(B){case Ui:i.blendFuncSeparate(i.ONE,i.ONE_MINUS_SRC_ALPHA,i.ONE,i.ONE_MINUS_SRC_ALPHA);break;case sa:i.blendFunc(i.ONE,i.ONE);break;case vl:i.blendFuncSeparate(i.ZERO,i.ONE_MINUS_SRC_COLOR,i.ZERO,i.ONE);break;case _l:i.blendFuncSeparate(i.ZERO,i.SRC_COLOR,i.ZERO,i.SRC_ALPHA);break;default:console.error("THREE.WebGLState: Invalid blending: ",B);break}else switch(B){case Ui:i.blendFuncSeparate(i.SRC_ALPHA,i.ONE_MINUS_SRC_ALPHA,i.ONE,i.ONE_MINUS_SRC_ALPHA);break;case sa:i.blendFunc(i.SRC_ALPHA,i.ONE);break;case vl:i.blendFuncSeparate(i.ZERO,i.ONE_MINUS_SRC_COLOR,i.ZERO,i.ONE);break;case _l:i.blendFunc(i.ZERO,i.SRC_COLOR);break;default:console.error("THREE.WebGLState: Invalid blending: ",B);break}_=null,R=null,w=null,I=null,S.set(0,0,0),v=0,C=B,P=Ze}return}Se=Se||re,$e=$e||ae,Ye=Ye||ve,(re!==g||Se!==A)&&(i.blendEquationSeparate(Ee[re],Ee[Se]),g=re,A=Se),(ae!==_||ve!==R||$e!==w||Ye!==I)&&(i.blendFuncSeparate(Te[ae],Te[ve],Te[$e],Te[Ye]),_=ae,R=ve,w=$e,I=Ye),(mt.equals(S)===!1||Rt!==v)&&(i.blendColor(mt.r,mt.g,mt.b,Rt),S.copy(mt),v=Rt),C=B,P=!1}function Qe(B,re){B.side===Ut?_e(i.CULL_FACE):De(i.CULL_FACE);let ae=B.side===Ht;re&&(ae=!ae),Ie(ae),B.blending===Ui&&B.transparent===!1?fe(Nn):fe(B.blending,B.blendEquation,B.blendSrc,B.blendDst,B.blendEquationAlpha,B.blendSrcAlpha,B.blendDstAlpha,B.blendColor,B.blendAlpha,B.premultipliedAlpha),l.setFunc(B.depthFunc),l.setTest(B.depthTest),l.setMask(B.depthWrite),o.setMask(B.colorWrite);let ve=B.stencilWrite;c.setTest(ve),ve&&(c.setMask(B.stencilWriteMask),c.setFunc(B.stencilFunc,B.stencilRef,B.stencilFuncMask),c.setOp(B.stencilFail,B.stencilZFail,B.stencilZPass)),U(B.polygonOffset,B.polygonOffsetFactor,B.polygonOffsetUnits),B.alphaToCoverage===!0?De(i.SAMPLE_ALPHA_TO_COVERAGE):_e(i.SAMPLE_ALPHA_TO_COVERAGE)}function Ie(B){G!==B&&(B?i.frontFace(i.CW):i.frontFace(i.CCW),G=B)}function M(B){B!==yh?(De(i.CULL_FACE),B!==$&&(B===El?i.cullFace(i.BACK):B===bh?i.cullFace(i.FRONT):i.cullFace(i.FRONT_AND_BACK))):_e(i.CULL_FACE),$=B}function b(B){B!==L&&(X&&i.lineWidth(B),L=B)}function U(B,re,ae){B?(De(i.POLYGON_OFFSET_FILL),(N!==re||V!==ae)&&(i.polygonOffset(re,ae),N=re,V=ae)):_e(i.POLYGON_OFFSET_FILL)}function te(B){B?De(i.SCISSOR_TEST):_e(i.SCISSOR_TEST)}function Z(B){B===void 0&&(B=i.TEXTURE0+Y-1),ne!==B&&(i.activeTexture(B),ne=B)}function ee(B,re,ae){ae===void 0&&(ne===null?ae=i.TEXTURE0+Y-1:ae=ne);let ve=he[ae];ve===void 0&&(ve={type:void 0,texture:void 0},he[ae]=ve),(ve.type!==B||ve.texture!==re)&&(ne!==ae&&(i.activeTexture(ae),ne=ae),i.bindTexture(B,re||Le[B]),ve.type=B,ve.texture=re)}function xe(){let B=he[ne];B!==void 0&&B.type!==void 0&&(i.bindTexture(B.type,null),B.type=void 0,B.texture=void 0)}function de(){try{i.compressedTexImage2D.apply(i,arguments)}catch(B){console.error("THREE.WebGLState:",B)}}function me(){try{i.compressedTexImage3D.apply(i,arguments)}catch(B){console.error("THREE.WebGLState:",B)}}function Me(){try{i.texSubImage2D.apply(i,arguments)}catch(B){console.error("THREE.WebGLState:",B)}}function Fe(){try{i.texSubImage3D.apply(i,arguments)}catch(B){console.error("THREE.WebGLState:",B)}}function J(){try{i.compressedTexSubImage2D.apply(i,arguments)}catch(B){console.error("THREE.WebGLState:",B)}}function qe(){try{i.compressedTexSubImage3D.apply(i,arguments)}catch(B){console.error("THREE.WebGLState:",B)}}function T(){try{i.texStorage2D.apply(i,arguments)}catch(B){console.error("THREE.WebGLState:",B)}}function j(){try{i.texStorage3D.apply(i,arguments)}catch(B){console.error("THREE.WebGLState:",B)}}function oe(){try{i.texImage2D.apply(i,arguments)}catch(B){console.error("THREE.WebGLState:",B)}}function ie(){try{i.texImage3D.apply(i,arguments)}catch(B){console.error("THREE.WebGLState:",B)}}function ye(B){ue.equals(B)===!1&&(i.scissor(B.x,B.y,B.z,B.w),ue.copy(B))}function ze(B){be.equals(B)===!1&&(i.viewport(B.x,B.y,B.z,B.w),be.copy(B))}function Xe(B,re){let ae=u.get(re);ae===void 0&&(ae=new WeakMap,u.set(re,ae));let ve=ae.get(B);ve===void 0&&(ve=i.getUniformBlockIndex(re,B.name),ae.set(B,ve))}function Oe(B,re){let ve=u.get(re).get(B);d.get(re)!==ve&&(i.uniformBlockBinding(re,ve,B.__bindingPointIndex),d.set(re,ve))}function se(){i.disable(i.BLEND),i.disable(i.CULL_FACE),i.disable(i.DEPTH_TEST),i.disable(i.POLYGON_OFFSET_FILL),i.disable(i.SCISSOR_TEST),i.disable(i.STENCIL_TEST),i.disable(i.SAMPLE_ALPHA_TO_COVERAGE),i.blendEquation(i.FUNC_ADD),i.blendFunc(i.ONE,i.ZERO),i.blendFuncSeparate(i.ONE,i.ZERO,i.ONE,i.ZERO),i.blendColor(0,0,0,0),i.colorMask(!0,!0,!0,!0),i.clearColor(0,0,0,0),i.depthMask(!0),i.depthFunc(i.LESS),i.clearDepth(1),i.stencilMask(4294967295),i.stencilFunc(i.ALWAYS,0,4294967295),i.stencilOp(i.KEEP,i.KEEP,i.KEEP),i.clearStencil(0),i.cullFace(i.BACK),i.frontFace(i.CCW),i.polygonOffset(0,0),i.activeTexture(i.TEXTURE0),i.bindFramebuffer(i.FRAMEBUFFER,null),n===!0&&(i.bindFramebuffer(i.DRAW_FRAMEBUFFER,null),i.bindFramebuffer(i.READ_FRAMEBUFFER,null)),i.useProgram(null),i.lineWidth(1),i.scissor(0,0,i.canvas.width,i.canvas.height),i.viewport(0,0,i.canvas.width,i.canvas.height),h={},ne=null,he={},p={},x=new WeakMap,y=[],f=null,m=!1,C=null,g=null,_=null,R=null,A=null,w=null,I=null,S=new Ge(0,0,0),v=0,P=!1,G=null,$=null,L=null,N=null,V=null,ue.set(0,0,i.canvas.width,i.canvas.height),be.set(0,0,i.canvas.width,i.canvas.height),o.reset(),l.reset(),c.reset()}return{buffers:{color:o,depth:l,stencil:c},enable:De,disable:_e,bindFramebuffer:We,drawBuffers:k,useProgram:pt,setBlending:fe,setMaterial:Qe,setFlipSided:Ie,setCullFace:M,setLineWidth:b,setPolygonOffset:U,setScissorTest:te,activeTexture:Z,bindTexture:ee,unbindTexture:xe,compressedTexImage2D:de,compressedTexImage3D:me,texImage2D:oe,texImage3D:ie,updateUBOMapping:Xe,uniformBlockBinding:Oe,texStorage2D:T,texStorage3D:j,texSubImage2D:Me,texSubImage3D:Fe,compressedTexSubImage2D:J,compressedTexSubImage3D:qe,scissor:ye,viewport:ze,reset:se}}function y0(i,e,t,n,r,a,s){let o=r.isWebGL2,l=e.has("WEBGL_multisampled_render_to_texture")?e.get("WEBGL_multisampled_render_to_texture"):null,c=typeof navigator>"u"?!1:/OculusBrowser/g.test(navigator.userAgent),d=new WeakMap,u,h=new WeakMap,p=!1;try{p=typeof OffscreenCanvas<"u"&&new OffscreenCanvas(1,1).getContext("2d")!==null}catch{}function x(M,b){return p?new OffscreenCanvas(M,b):fa("canvas")}function y(M,b,U,te){let Z=1;if((M.width>te||M.height>te)&&(Z=te/Math.max(M.width,M.height)),Z<1||b===!0)if(typeof HTMLImageElement<"u"&&M instanceof HTMLImageElement||typeof HTMLCanvasElement<"u"&&M instanceof HTMLCanvasElement||typeof ImageBitmap<"u"&&M instanceof ImageBitmap){let ee=b?ma:Math.floor,xe=ee(Z*M.width),de=ee(Z*M.height);u===void 0&&(u=x(xe,de));let me=U?x(xe,de):u;return me.width=xe,me.height=de,me.getContext("2d").drawImage(M,0,0,xe,de),console.warn("THREE.WebGLRenderer: Texture has been resized from ("+M.width+"x"+M.height+") to ("+xe+"x"+de+")."),me}else return"data"in M&&console.warn("THREE.WebGLRenderer: Image in DataTexture is too big ("+M.width+"x"+M.height+")."),M;return M}function f(M){return Ks(M.width)&&Ks(M.height)}function m(M){return o?!1:M.wrapS!==an||M.wrapT!==an||M.minFilter!==lt&&M.minFilter!==gt}function C(M,b){return M.generateMipmaps&&b&&M.minFilter!==lt&&M.minFilter!==gt}function g(M){i.generateMipmap(M)}function _(M,b,U,te,Z=!1){if(o===!1)return b;if(M!==null){if(i[M]!==void 0)return i[M];console.warn("THREE.WebGLRenderer: Attempt to use non-existing WebGL internal format '"+M+"'")}let ee=b;if(b===i.RED&&(U===i.FLOAT&&(ee=i.R32F),U===i.HALF_FLOAT&&(ee=i.R16F),U===i.UNSIGNED_BYTE&&(ee=i.R8)),b===i.RED_INTEGER&&(U===i.UNSIGNED_BYTE&&(ee=i.R8UI),U===i.UNSIGNED_SHORT&&(ee=i.R16UI),U===i.UNSIGNED_INT&&(ee=i.R32UI),U===i.BYTE&&(ee=i.R8I),U===i.SHORT&&(ee=i.R16I),U===i.INT&&(ee=i.R32I)),b===i.RG&&(U===i.FLOAT&&(ee=i.RG32F),U===i.HALF_FLOAT&&(ee=i.RG16F),U===i.UNSIGNED_BYTE&&(ee=i.RG8)),b===i.RGBA){let xe=Z?da:je.getTransfer(te);U===i.FLOAT&&(ee=i.RGBA32F),U===i.HALF_FLOAT&&(ee=i.RGBA16F),U===i.UNSIGNED_BYTE&&(ee=xe===et?i.SRGB8_ALPHA8:i.RGBA8),U===i.UNSIGNED_SHORT_4_4_4_4&&(ee=i.RGBA4),U===i.UNSIGNED_SHORT_5_5_5_1&&(ee=i.RGB5_A1)}return(ee===i.R16F||ee===i.R32F||ee===i.RG16F||ee===i.RG32F||ee===i.RGBA16F||ee===i.RGBA32F)&&e.get("EXT_color_buffer_float"),ee}function R(M,b,U){return C(M,U)===!0||M.isFramebufferTexture&&M.minFilter!==lt&&M.minFilter!==gt?Math.log2(Math.max(b.width,b.height))+1:M.mipmaps!==void 0&&M.mipmaps.length>0?M.mipmaps.length:M.isCompressedTexture&&Array.isArray(M.image)?b.mipmaps.length:1}function A(M){return M===lt||M===Al||M===ps?i.NEAREST:i.LINEAR}function w(M){let b=M.target;b.removeEventListener("dispose",w),S(b),b.isVideoTexture&&d.delete(b)}function I(M){let b=M.target;b.removeEventListener("dispose",I),P(b)}function S(M){let b=n.get(M);if(b.__webglInit===void 0)return;let U=M.source,te=h.get(U);if(te){let Z=te[b.__cacheKey];Z.usedTimes--,Z.usedTimes===0&&v(M),Object.keys(te).length===0&&h.delete(U)}n.remove(M)}function v(M){let b=n.get(M);i.deleteTexture(b.__webglTexture);let U=M.source,te=h.get(U);delete te[b.__cacheKey],s.memory.textures--}function P(M){let b=M.texture,U=n.get(M),te=n.get(b);if(te.__webglTexture!==void 0&&(i.deleteTexture(te.__webglTexture),s.memory.textures--),M.depthTexture&&M.depthTexture.dispose(),M.isWebGLCubeRenderTarget)for(let Z=0;Z<6;Z++){if(Array.isArray(U.__webglFramebuffer[Z]))for(let ee=0;ee<U.__webglFramebuffer[Z].length;ee++)i.deleteFramebuffer(U.__webglFramebuffer[Z][ee]);else i.deleteFramebuffer(U.__webglFramebuffer[Z]);U.__webglDepthbuffer&&i.deleteRenderbuffer(U.__webglDepthbuffer[Z])}else{if(Array.isArray(U.__webglFramebuffer))for(let Z=0;Z<U.__webglFramebuffer.length;Z++)i.deleteFramebuffer(U.__webglFramebuffer[Z]);else i.deleteFramebuffer(U.__webglFramebuffer);if(U.__webglDepthbuffer&&i.deleteRenderbuffer(U.__webglDepthbuffer),U.__webglMultisampledFramebuffer&&i.deleteFramebuffer(U.__webglMultisampledFramebuffer),U.__webglColorRenderbuffer)for(let Z=0;Z<U.__webglColorRenderbuffer.length;Z++)U.__webglColorRenderbuffer[Z]&&i.deleteRenderbuffer(U.__webglColorRenderbuffer[Z]);U.__webglDepthRenderbuffer&&i.deleteRenderbuffer(U.__webglDepthRenderbuffer)}if(M.isWebGLMultipleRenderTargets)for(let Z=0,ee=b.length;Z<ee;Z++){let xe=n.get(b[Z]);xe.__webglTexture&&(i.deleteTexture(xe.__webglTexture),s.memory.textures--),n.remove(b[Z])}n.remove(b),n.remove(M)}let G=0;function $(){G=0}function L(){let M=G;return M>=r.maxTextures&&console.warn("THREE.WebGLTextures: Trying to use "+M+" texture units while this GPU supports only "+r.maxTextures),G+=1,M}function N(M){let b=[];return b.push(M.wrapS),b.push(M.wrapT),b.push(M.wrapR||0),b.push(M.magFilter),b.push(M.minFilter),b.push(M.anisotropy),b.push(M.internalFormat),b.push(M.format),b.push(M.type),b.push(M.generateMipmaps),b.push(M.premultiplyAlpha),b.push(M.flipY),b.push(M.unpackAlignment),b.push(M.colorSpace),b.join()}function V(M,b){let U=n.get(M);if(M.isVideoTexture&&Qe(M),M.isRenderTargetTexture===!1&&M.version>0&&U.__version!==M.version){let te=M.image;if(te===null)console.warn("THREE.WebGLRenderer: Texture marked for update but no image data found.");else if(te.complete===!1)console.warn("THREE.WebGLRenderer: Texture marked for update but image is incomplete");else{ue(U,M,b);return}}t.bindTexture(i.TEXTURE_2D,U.__webglTexture,i.TEXTURE0+b)}function Y(M,b){let U=n.get(M);if(M.version>0&&U.__version!==M.version){ue(U,M,b);return}t.bindTexture(i.TEXTURE_2D_ARRAY,U.__webglTexture,i.TEXTURE0+b)}function X(M,b){let U=n.get(M);if(M.version>0&&U.__version!==M.version){ue(U,M,b);return}t.bindTexture(i.TEXTURE_3D,U.__webglTexture,i.TEXTURE0+b)}function q(M,b){let U=n.get(M);if(M.version>0&&U.__version!==M.version){be(U,M,b);return}t.bindTexture(i.TEXTURE_CUBE_MAP,U.__webglTexture,i.TEXTURE0+b)}let Q={[Vi]:i.REPEAT,[an]:i.CLAMP_TO_EDGE,[Ys]:i.MIRRORED_REPEAT},ne={[lt]:i.NEAREST,[Al]:i.NEAREST_MIPMAP_NEAREST,[ps]:i.NEAREST_MIPMAP_LINEAR,[gt]:i.LINEAR,[Zh]:i.LINEAR_MIPMAP_NEAREST,[ri]:i.LINEAR_MIPMAP_LINEAR},he={[cp]:i.NEVER,[fp]:i.ALWAYS,[dp]:i.LESS,[ld]:i.LEQUAL,[up]:i.EQUAL,[mp]:i.GEQUAL,[hp]:i.GREATER,[pp]:i.NOTEQUAL};function W(M,b,U){if(U?(i.texParameteri(M,i.TEXTURE_WRAP_S,Q[b.wrapS]),i.texParameteri(M,i.TEXTURE_WRAP_T,Q[b.wrapT]),(M===i.TEXTURE_3D||M===i.TEXTURE_2D_ARRAY)&&i.texParameteri(M,i.TEXTURE_WRAP_R,Q[b.wrapR]),i.texParameteri(M,i.TEXTURE_MAG_FILTER,ne[b.magFilter]),i.texParameteri(M,i.TEXTURE_MIN_FILTER,ne[b.minFilter])):(i.texParameteri(M,i.TEXTURE_WRAP_S,i.CLAMP_TO_EDGE),i.texParameteri(M,i.TEXTURE_WRAP_T,i.CLAMP_TO_EDGE),(M===i.TEXTURE_3D||M===i.TEXTURE_2D_ARRAY)&&i.texParameteri(M,i.TEXTURE_WRAP_R,i.CLAMP_TO_EDGE),(b.wrapS!==an||b.wrapT!==an)&&console.warn("THREE.WebGLRenderer: Texture is not power of two. Texture.wrapS and Texture.wrapT should be set to THREE.ClampToEdgeWrapping."),i.texParameteri(M,i.TEXTURE_MAG_FILTER,A(b.magFilter)),i.texParameteri(M,i.TEXTURE_MIN_FILTER,A(b.minFilter)),b.minFilter!==lt&&b.minFilter!==gt&&console.warn("THREE.WebGLRenderer: Texture is not power of two. Texture.minFilter should be set to THREE.NearestFilter or THREE.LinearFilter.")),b.compareFunction&&(i.texParameteri(M,i.TEXTURE_COMPARE_MODE,i.COMPARE_REF_TO_TEXTURE),i.texParameteri(M,i.TEXTURE_COMPARE_FUNC,he[b.compareFunction])),e.has("EXT_texture_filter_anisotropic")===!0){let te=e.get("EXT_texture_filter_anisotropic");if(b.magFilter===lt||b.minFilter!==ps&&b.minFilter!==ri||b.type===Fn&&e.has("OES_texture_float_linear")===!1||o===!1&&b.type===ur&&e.has("OES_texture_half_float_linear")===!1)return;(b.anisotropy>1||n.get(b).__currentAnisotropy)&&(i.texParameterf(M,te.TEXTURE_MAX_ANISOTROPY_EXT,Math.min(b.anisotropy,r.getMaxAnisotropy())),n.get(b).__currentAnisotropy=b.anisotropy)}}function K(M,b){let U=!1;M.__webglInit===void 0&&(M.__webglInit=!0,b.addEventListener("dispose",w));let te=b.source,Z=h.get(te);Z===void 0&&(Z={},h.set(te,Z));let ee=N(b);if(ee!==M.__cacheKey){Z[ee]===void 0&&(Z[ee]={texture:i.createTexture(),usedTimes:0},s.memory.textures++,U=!0),Z[ee].usedTimes++;let xe=Z[M.__cacheKey];xe!==void 0&&(Z[M.__cacheKey].usedTimes--,xe.usedTimes===0&&v(b)),M.__cacheKey=ee,M.__webglTexture=Z[ee].texture}return U}function ue(M,b,U){let te=i.TEXTURE_2D;(b.isDataArrayTexture||b.isCompressedArrayTexture)&&(te=i.TEXTURE_2D_ARRAY),b.isData3DTexture&&(te=i.TEXTURE_3D);let Z=K(M,b),ee=b.source;t.bindTexture(te,M.__webglTexture,i.TEXTURE0+U);let xe=n.get(ee);if(ee.version!==xe.__version||Z===!0){t.activeTexture(i.TEXTURE0+U);let de=je.getPrimaries(je.workingColorSpace),me=b.colorSpace===Kt?null:je.getPrimaries(b.colorSpace),Me=b.colorSpace===Kt||de===me?i.NONE:i.BROWSER_DEFAULT_WEBGL;i.pixelStorei(i.UNPACK_FLIP_Y_WEBGL,b.flipY),i.pixelStorei(i.UNPACK_PREMULTIPLY_ALPHA_WEBGL,b.premultiplyAlpha),i.pixelStorei(i.UNPACK_ALIGNMENT,b.unpackAlignment),i.pixelStorei(i.UNPACK_COLORSPACE_CONVERSION_WEBGL,Me);let Fe=m(b)&&f(b.image)===!1,J=y(b.image,Fe,!1,r.maxTextureSize);J=Ie(b,J);let qe=f(J)||o,T=a.convert(b.format,b.colorSpace),j=a.convert(b.type),oe=_(b.internalFormat,T,j,b.colorSpace,b.isVideoTexture);W(te,b,qe);let ie,ye=b.mipmaps,ze=o&&b.isVideoTexture!==!0&&oe!==ad,Xe=xe.__version===void 0||Z===!0,Oe=R(b,J,qe);if(b.isDepthTexture)oe=i.DEPTH_COMPONENT,o?b.type===Fn?oe=i.DEPTH_COMPONENT32F:b.type===Pn?oe=i.DEPTH_COMPONENT24:b.type===ti?oe=i.DEPTH24_STENCIL8:oe=i.DEPTH_COMPONENT16:b.type===Fn&&console.error("WebGLRenderer: Floating point depth texture requires WebGL2."),b.format===ni&&oe===i.DEPTH_COMPONENT&&b.type!==Ro&&b.type!==Pn&&(console.warn("THREE.WebGLRenderer: Use UnsignedShortType or UnsignedIntType for DepthFormat DepthTexture."),b.type=Pn,j=a.convert(b.type)),b.format===Wi&&oe===i.DEPTH_COMPONENT&&(oe=i.DEPTH_STENCIL,b.type!==ti&&(console.warn("THREE.WebGLRenderer: Use UnsignedInt248Type for DepthStencilFormat DepthTexture."),b.type=ti,j=a.convert(b.type))),Xe&&(ze?t.texStorage2D(i.TEXTURE_2D,1,oe,J.width,J.height):t.texImage2D(i.TEXTURE_2D,0,oe,J.width,J.height,0,T,j,null));else if(b.isDataTexture)if(ye.length>0&&qe){ze&&Xe&&t.texStorage2D(i.TEXTURE_2D,Oe,oe,ye[0].width,ye[0].height);for(let se=0,B=ye.length;se<B;se++)ie=ye[se],ze?t.texSubImage2D(i.TEXTURE_2D,se,0,0,ie.width,ie.height,T,j,ie.data):t.texImage2D(i.TEXTURE_2D,se,oe,ie.width,ie.height,0,T,j,ie.data);b.generateMipmaps=!1}else ze?(Xe&&t.texStorage2D(i.TEXTURE_2D,Oe,oe,J.width,J.height),t.texSubImage2D(i.TEXTURE_2D,0,0,0,J.width,J.height,T,j,J.data)):t.texImage2D(i.TEXTURE_2D,0,oe,J.width,J.height,0,T,j,J.data);else if(b.isCompressedTexture)if(b.isCompressedArrayTexture){ze&&Xe&&t.texStorage3D(i.TEXTURE_2D_ARRAY,Oe,oe,ye[0].width,ye[0].height,J.depth);for(let se=0,B=ye.length;se<B;se++)ie=ye[se],b.format!==yt?T!==null?ze?t.compressedTexSubImage3D(i.TEXTURE_2D_ARRAY,se,0,0,0,ie.width,ie.height,J.depth,T,ie.data,0,0):t.compressedTexImage3D(i.TEXTURE_2D_ARRAY,se,oe,ie.width,ie.height,J.depth,0,ie.data,0,0):console.warn("THREE.WebGLRenderer: Attempt to load unsupported compressed texture format in .uploadTexture()"):ze?t.texSubImage3D(i.TEXTURE_2D_ARRAY,se,0,0,0,ie.width,ie.height,J.depth,T,j,ie.data):t.texImage3D(i.TEXTURE_2D_ARRAY,se,oe,ie.width,ie.height,J.depth,0,T,j,ie.data)}else{ze&&Xe&&t.texStorage2D(i.TEXTURE_2D,Oe,oe,ye[0].width,ye[0].height);for(let se=0,B=ye.length;se<B;se++)ie=ye[se],b.format!==yt?T!==null?ze?t.compressedTexSubImage2D(i.TEXTURE_2D,se,0,0,ie.width,ie.height,T,ie.data):t.compressedTexImage2D(i.TEXTURE_2D,se,oe,ie.width,ie.height,0,ie.data):console.warn("THREE.WebGLRenderer: Attempt to load unsupported compressed texture format in .uploadTexture()"):ze?t.texSubImage2D(i.TEXTURE_2D,se,0,0,ie.width,ie.height,T,j,ie.data):t.texImage2D(i.TEXTURE_2D,se,oe,ie.width,ie.height,0,T,j,ie.data)}else if(b.isDataArrayTexture)ze?(Xe&&t.texStorage3D(i.TEXTURE_2D_ARRAY,Oe,oe,J.width,J.height,J.depth),t.texSubImage3D(i.TEXTURE_2D_ARRAY,0,0,0,0,J.width,J.height,J.depth,T,j,J.data)):t.texImage3D(i.TEXTURE_2D_ARRAY,0,oe,J.width,J.height,J.depth,0,T,j,J.data);else if(b.isData3DTexture)ze?(Xe&&t.texStorage3D(i.TEXTURE_3D,Oe,oe,J.width,J.height,J.depth),t.texSubImage3D(i.TEXTURE_3D,0,0,0,0,J.width,J.height,J.depth,T,j,J.data)):t.texImage3D(i.TEXTURE_3D,0,oe,J.width,J.height,J.depth,0,T,j,J.data);else if(b.isFramebufferTexture){if(Xe)if(ze)t.texStorage2D(i.TEXTURE_2D,Oe,oe,J.width,J.height);else{let se=J.width,B=J.height;for(let re=0;re<Oe;re++)t.texImage2D(i.TEXTURE_2D,re,oe,se,B,0,T,j,null),se>>=1,B>>=1}}else if(ye.length>0&&qe){ze&&Xe&&t.texStorage2D(i.TEXTURE_2D,Oe,oe,ye[0].width,ye[0].height);for(let se=0,B=ye.length;se<B;se++)ie=ye[se],ze?t.texSubImage2D(i.TEXTURE_2D,se,0,0,T,j,ie):t.texImage2D(i.TEXTURE_2D,se,oe,T,j,ie);b.generateMipmaps=!1}else ze?(Xe&&t.texStorage2D(i.TEXTURE_2D,Oe,oe,J.width,J.height),t.texSubImage2D(i.TEXTURE_2D,0,0,0,T,j,J)):t.texImage2D(i.TEXTURE_2D,0,oe,T,j,J);C(b,qe)&&g(te),xe.__version=ee.version,b.onUpdate&&b.onUpdate(b)}M.__version=b.version}function be(M,b,U){if(b.image.length!==6)return;let te=K(M,b),Z=b.source;t.bindTexture(i.TEXTURE_CUBE_MAP,M.__webglTexture,i.TEXTURE0+U);let ee=n.get(Z);if(Z.version!==ee.__version||te===!0){t.activeTexture(i.TEXTURE0+U);let xe=je.getPrimaries(je.workingColorSpace),de=b.colorSpace===Kt?null:je.getPrimaries(b.colorSpace),me=b.colorSpace===Kt||xe===de?i.NONE:i.BROWSER_DEFAULT_WEBGL;i.pixelStorei(i.UNPACK_FLIP_Y_WEBGL,b.flipY),i.pixelStorei(i.UNPACK_PREMULTIPLY_ALPHA_WEBGL,b.premultiplyAlpha),i.pixelStorei(i.UNPACK_ALIGNMENT,b.unpackAlignment),i.pixelStorei(i.UNPACK_COLORSPACE_CONVERSION_WEBGL,me);let Me=b.isCompressedTexture||b.image[0].isCompressedTexture,Fe=b.image[0]&&b.image[0].isDataTexture,J=[];for(let se=0;se<6;se++)!Me&&!Fe?J[se]=y(b.image[se],!1,!0,r.maxCubemapSize):J[se]=Fe?b.image[se].image:b.image[se],J[se]=Ie(b,J[se]);let qe=J[0],T=f(qe)||o,j=a.convert(b.format,b.colorSpace),oe=a.convert(b.type),ie=_(b.internalFormat,j,oe,b.colorSpace),ye=o&&b.isVideoTexture!==!0,ze=ee.__version===void 0||te===!0,Xe=R(b,qe,T);W(i.TEXTURE_CUBE_MAP,b,T);let Oe;if(Me){ye&&ze&&t.texStorage2D(i.TEXTURE_CUBE_MAP,Xe,ie,qe.width,qe.height);for(let se=0;se<6;se++){Oe=J[se].mipmaps;for(let B=0;B<Oe.length;B++){let re=Oe[B];b.format!==yt?j!==null?ye?t.compressedTexSubImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+se,B,0,0,re.width,re.height,j,re.data):t.compressedTexImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+se,B,ie,re.width,re.height,0,re.data):console.warn("THREE.WebGLRenderer: Attempt to load unsupported compressed texture format in .setTextureCube()"):ye?t.texSubImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+se,B,0,0,re.width,re.height,j,oe,re.data):t.texImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+se,B,ie,re.width,re.height,0,j,oe,re.data)}}}else{Oe=b.mipmaps,ye&&ze&&(Oe.length>0&&Xe++,t.texStorage2D(i.TEXTURE_CUBE_MAP,Xe,ie,J[0].width,J[0].height));for(let se=0;se<6;se++)if(Fe){ye?t.texSubImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+se,0,0,0,J[se].width,J[se].height,j,oe,J[se].data):t.texImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+se,0,ie,J[se].width,J[se].height,0,j,oe,J[se].data);for(let B=0;B<Oe.length;B++){let ae=Oe[B].image[se].image;ye?t.texSubImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+se,B+1,0,0,ae.width,ae.height,j,oe,ae.data):t.texImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+se,B+1,ie,ae.width,ae.height,0,j,oe,ae.data)}}else{ye?t.texSubImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+se,0,0,0,j,oe,J[se]):t.texImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+se,0,ie,j,oe,J[se]);for(let B=0;B<Oe.length;B++){let re=Oe[B];ye?t.texSubImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+se,B+1,0,0,j,oe,re.image[se]):t.texImage2D(i.TEXTURE_CUBE_MAP_POSITIVE_X+se,B+1,ie,j,oe,re.image[se])}}}C(b,T)&&g(i.TEXTURE_CUBE_MAP),ee.__version=Z.version,b.onUpdate&&b.onUpdate(b)}M.__version=b.version}function ge(M,b,U,te,Z,ee){let xe=a.convert(U.format,U.colorSpace),de=a.convert(U.type),me=_(U.internalFormat,xe,de,U.colorSpace);if(!n.get(b).__hasExternalTextures){let Fe=Math.max(1,b.width>>ee),J=Math.max(1,b.height>>ee);Z===i.TEXTURE_3D||Z===i.TEXTURE_2D_ARRAY?t.texImage3D(Z,ee,me,Fe,J,b.depth,0,xe,de,null):t.texImage2D(Z,ee,me,Fe,J,0,xe,de,null)}t.bindFramebuffer(i.FRAMEBUFFER,M),fe(b)?l.framebufferTexture2DMultisampleEXT(i.FRAMEBUFFER,te,Z,n.get(U).__webglTexture,0,Te(b)):(Z===i.TEXTURE_2D||Z>=i.TEXTURE_CUBE_MAP_POSITIVE_X&&Z<=i.TEXTURE_CUBE_MAP_NEGATIVE_Z)&&i.framebufferTexture2D(i.FRAMEBUFFER,te,Z,n.get(U).__webglTexture,ee),t.bindFramebuffer(i.FRAMEBUFFER,null)}function Le(M,b,U){if(i.bindRenderbuffer(i.RENDERBUFFER,M),b.depthBuffer&&!b.stencilBuffer){let te=o===!0?i.DEPTH_COMPONENT24:i.DEPTH_COMPONENT16;if(U||fe(b)){let Z=b.depthTexture;Z&&Z.isDepthTexture&&(Z.type===Fn?te=i.DEPTH_COMPONENT32F:Z.type===Pn&&(te=i.DEPTH_COMPONENT24));let ee=Te(b);fe(b)?l.renderbufferStorageMultisampleEXT(i.RENDERBUFFER,ee,te,b.width,b.height):i.renderbufferStorageMultisample(i.RENDERBUFFER,ee,te,b.width,b.height)}else i.renderbufferStorage(i.RENDERBUFFER,te,b.width,b.height);i.framebufferRenderbuffer(i.FRAMEBUFFER,i.DEPTH_ATTACHMENT,i.RENDERBUFFER,M)}else if(b.depthBuffer&&b.stencilBuffer){let te=Te(b);U&&fe(b)===!1?i.renderbufferStorageMultisample(i.RENDERBUFFER,te,i.DEPTH24_STENCIL8,b.width,b.height):fe(b)?l.renderbufferStorageMultisampleEXT(i.RENDERBUFFER,te,i.DEPTH24_STENCIL8,b.width,b.height):i.renderbufferStorage(i.RENDERBUFFER,i.DEPTH_STENCIL,b.width,b.height),i.framebufferRenderbuffer(i.FRAMEBUFFER,i.DEPTH_STENCIL_ATTACHMENT,i.RENDERBUFFER,M)}else{let te=b.isWebGLMultipleRenderTargets===!0?b.texture:[b.texture];for(let Z=0;Z<te.length;Z++){let ee=te[Z],xe=a.convert(ee.format,ee.colorSpace),de=a.convert(ee.type),me=_(ee.internalFormat,xe,de,ee.colorSpace),Me=Te(b);U&&fe(b)===!1?i.renderbufferStorageMultisample(i.RENDERBUFFER,Me,me,b.width,b.height):fe(b)?l.renderbufferStorageMultisampleEXT(i.RENDERBUFFER,Me,me,b.width,b.height):i.renderbufferStorage(i.RENDERBUFFER,me,b.width,b.height)}}i.bindRenderbuffer(i.RENDERBUFFER,null)}function De(M,b){if(b&&b.isWebGLCubeRenderTarget)throw new Error("Depth Texture with cube render targets is not supported");if(t.bindFramebuffer(i.FRAMEBUFFER,M),!(b.depthTexture&&b.depthTexture.isDepthTexture))throw new Error("renderTarget.depthTexture must be an instance of THREE.DepthTexture");(!n.get(b.depthTexture).__webglTexture||b.depthTexture.image.width!==b.width||b.depthTexture.image.height!==b.height)&&(b.depthTexture.image.width=b.width,b.depthTexture.image.height=b.height,b.depthTexture.needsUpdate=!0),V(b.depthTexture,0);let te=n.get(b.depthTexture).__webglTexture,Z=Te(b);if(b.depthTexture.format===ni)fe(b)?l.framebufferTexture2DMultisampleEXT(i.FRAMEBUFFER,i.DEPTH_ATTACHMENT,i.TEXTURE_2D,te,0,Z):i.framebufferTexture2D(i.FRAMEBUFFER,i.DEPTH_ATTACHMENT,i.TEXTURE_2D,te,0);else if(b.depthTexture.format===Wi)fe(b)?l.framebufferTexture2DMultisampleEXT(i.FRAMEBUFFER,i.DEPTH_STENCIL_ATTACHMENT,i.TEXTURE_2D,te,0,Z):i.framebufferTexture2D(i.FRAMEBUFFER,i.DEPTH_STENCIL_ATTACHMENT,i.TEXTURE_2D,te,0);else throw new Error("Unknown depthTexture format")}function _e(M){let b=n.get(M),U=M.isWebGLCubeRenderTarget===!0;if(M.depthTexture&&!b.__autoAllocateDepthBuffer){if(U)throw new Error("target.depthTexture not supported in Cube render targets");De(b.__webglFramebuffer,M)}else if(U){b.__webglDepthbuffer=[];for(let te=0;te<6;te++)t.bindFramebuffer(i.FRAMEBUFFER,b.__webglFramebuffer[te]),b.__webglDepthbuffer[te]=i.createRenderbuffer(),Le(b.__webglDepthbuffer[te],M,!1)}else t.bindFramebuffer(i.FRAMEBUFFER,b.__webglFramebuffer),b.__webglDepthbuffer=i.createRenderbuffer(),Le(b.__webglDepthbuffer,M,!1);t.bindFramebuffer(i.FRAMEBUFFER,null)}function We(M,b,U){let te=n.get(M);b!==void 0&&ge(te.__webglFramebuffer,M,M.texture,i.COLOR_ATTACHMENT0,i.TEXTURE_2D,0),U!==void 0&&_e(M)}function k(M){let b=M.texture,U=n.get(M),te=n.get(b);M.addEventListener("dispose",I),M.isWebGLMultipleRenderTargets!==!0&&(te.__webglTexture===void 0&&(te.__webglTexture=i.createTexture()),te.__version=b.version,s.memory.textures++);let Z=M.isWebGLCubeRenderTarget===!0,ee=M.isWebGLMultipleRenderTargets===!0,xe=f(M)||o;if(Z){U.__webglFramebuffer=[];for(let de=0;de<6;de++)if(o&&b.mipmaps&&b.mipmaps.length>0){U.__webglFramebuffer[de]=[];for(let me=0;me<b.mipmaps.length;me++)U.__webglFramebuffer[de][me]=i.createFramebuffer()}else U.__webglFramebuffer[de]=i.createFramebuffer()}else{if(o&&b.mipmaps&&b.mipmaps.length>0){U.__webglFramebuffer=[];for(let de=0;de<b.mipmaps.length;de++)U.__webglFramebuffer[de]=i.createFramebuffer()}else U.__webglFramebuffer=i.createFramebuffer();if(ee)if(r.drawBuffers){let de=M.texture;for(let me=0,Me=de.length;me<Me;me++){let Fe=n.get(de[me]);Fe.__webglTexture===void 0&&(Fe.__webglTexture=i.createTexture(),s.memory.textures++)}}else console.warn("THREE.WebGLRenderer: WebGLMultipleRenderTargets can only be used with WebGL2 or WEBGL_draw_buffers extension.");if(o&&M.samples>0&&fe(M)===!1){let de=ee?b:[b];U.__webglMultisampledFramebuffer=i.createFramebuffer(),U.__webglColorRenderbuffer=[],t.bindFramebuffer(i.FRAMEBUFFER,U.__webglMultisampledFramebuffer);for(let me=0;me<de.length;me++){let Me=de[me];U.__webglColorRenderbuffer[me]=i.createRenderbuffer(),i.bindRenderbuffer(i.RENDERBUFFER,U.__webglColorRenderbuffer[me]);let Fe=a.convert(Me.format,Me.colorSpace),J=a.convert(Me.type),qe=_(Me.internalFormat,Fe,J,Me.colorSpace,M.isXRRenderTarget===!0),T=Te(M);i.renderbufferStorageMultisample(i.RENDERBUFFER,T,qe,M.width,M.height),i.framebufferRenderbuffer(i.FRAMEBUFFER,i.COLOR_ATTACHMENT0+me,i.RENDERBUFFER,U.__webglColorRenderbuffer[me])}i.bindRenderbuffer(i.RENDERBUFFER,null),M.depthBuffer&&(U.__webglDepthRenderbuffer=i.createRenderbuffer(),Le(U.__webglDepthRenderbuffer,M,!0)),t.bindFramebuffer(i.FRAMEBUFFER,null)}}if(Z){t.bindTexture(i.TEXTURE_CUBE_MAP,te.__webglTexture),W(i.TEXTURE_CUBE_MAP,b,xe);for(let de=0;de<6;de++)if(o&&b.mipmaps&&b.mipmaps.length>0)for(let me=0;me<b.mipmaps.length;me++)ge(U.__webglFramebuffer[de][me],M,b,i.COLOR_ATTACHMENT0,i.TEXTURE_CUBE_MAP_POSITIVE_X+de,me);else ge(U.__webglFramebuffer[de],M,b,i.COLOR_ATTACHMENT0,i.TEXTURE_CUBE_MAP_POSITIVE_X+de,0);C(b,xe)&&g(i.TEXTURE_CUBE_MAP),t.unbindTexture()}else if(ee){let de=M.texture;for(let me=0,Me=de.length;me<Me;me++){let Fe=de[me],J=n.get(Fe);t.bindTexture(i.TEXTURE_2D,J.__webglTexture),W(i.TEXTURE_2D,Fe,xe),ge(U.__webglFramebuffer,M,Fe,i.COLOR_ATTACHMENT0+me,i.TEXTURE_2D,0),C(Fe,xe)&&g(i.TEXTURE_2D)}t.unbindTexture()}else{let de=i.TEXTURE_2D;if((M.isWebGL3DRenderTarget||M.isWebGLArrayRenderTarget)&&(o?de=M.isWebGL3DRenderTarget?i.TEXTURE_3D:i.TEXTURE_2D_ARRAY:console.error("THREE.WebGLTextures: THREE.Data3DTexture and THREE.DataArrayTexture only supported with WebGL2.")),t.bindTexture(de,te.__webglTexture),W(de,b,xe),o&&b.mipmaps&&b.mipmaps.length>0)for(let me=0;me<b.mipmaps.length;me++)ge(U.__webglFramebuffer[me],M,b,i.COLOR_ATTACHMENT0,de,me);else ge(U.__webglFramebuffer,M,b,i.COLOR_ATTACHMENT0,de,0);C(b,xe)&&g(de),t.unbindTexture()}M.depthBuffer&&_e(M)}function pt(M){let b=f(M)||o,U=M.isWebGLMultipleRenderTargets===!0?M.texture:[M.texture];for(let te=0,Z=U.length;te<Z;te++){let ee=U[te];if(C(ee,b)){let xe=M.isWebGLCubeRenderTarget?i.TEXTURE_CUBE_MAP:i.TEXTURE_2D,de=n.get(ee).__webglTexture;t.bindTexture(xe,de),g(xe),t.unbindTexture()}}}function Ee(M){if(o&&M.samples>0&&fe(M)===!1){let b=M.isWebGLMultipleRenderTargets?M.texture:[M.texture],U=M.width,te=M.height,Z=i.COLOR_BUFFER_BIT,ee=[],xe=M.stencilBuffer?i.DEPTH_STENCIL_ATTACHMENT:i.DEPTH_ATTACHMENT,de=n.get(M),me=M.isWebGLMultipleRenderTargets===!0;if(me)for(let Me=0;Me<b.length;Me++)t.bindFramebuffer(i.FRAMEBUFFER,de.__webglMultisampledFramebuffer),i.framebufferRenderbuffer(i.FRAMEBUFFER,i.COLOR_ATTACHMENT0+Me,i.RENDERBUFFER,null),t.bindFramebuffer(i.FRAMEBUFFER,de.__webglFramebuffer),i.framebufferTexture2D(i.DRAW_FRAMEBUFFER,i.COLOR_ATTACHMENT0+Me,i.TEXTURE_2D,null,0);t.bindFramebuffer(i.READ_FRAMEBUFFER,de.__webglMultisampledFramebuffer),t.bindFramebuffer(i.DRAW_FRAMEBUFFER,de.__webglFramebuffer);for(let Me=0;Me<b.length;Me++){ee.push(i.COLOR_ATTACHMENT0+Me),M.depthBuffer&&ee.push(xe);let Fe=de.__ignoreDepthValues!==void 0?de.__ignoreDepthValues:!1;if(Fe===!1&&(M.depthBuffer&&(Z|=i.DEPTH_BUFFER_BIT),M.stencilBuffer&&(Z|=i.STENCIL_BUFFER_BIT)),me&&i.framebufferRenderbuffer(i.READ_FRAMEBUFFER,i.COLOR_ATTACHMENT0,i.RENDERBUFFER,de.__webglColorRenderbuffer[Me]),Fe===!0&&(i.invalidateFramebuffer(i.READ_FRAMEBUFFER,[xe]),i.invalidateFramebuffer(i.DRAW_FRAMEBUFFER,[xe])),me){let J=n.get(b[Me]).__webglTexture;i.framebufferTexture2D(i.DRAW_FRAMEBUFFER,i.COLOR_ATTACHMENT0,i.TEXTURE_2D,J,0)}i.blitFramebuffer(0,0,U,te,0,0,U,te,Z,i.NEAREST),c&&i.invalidateFramebuffer(i.READ_FRAMEBUFFER,ee)}if(t.bindFramebuffer(i.READ_FRAMEBUFFER,null),t.bindFramebuffer(i.DRAW_FRAMEBUFFER,null),me)for(let Me=0;Me<b.length;Me++){t.bindFramebuffer(i.FRAMEBUFFER,de.__webglMultisampledFramebuffer),i.framebufferRenderbuffer(i.FRAMEBUFFER,i.COLOR_ATTACHMENT0+Me,i.RENDERBUFFER,de.__webglColorRenderbuffer[Me]);let Fe=n.get(b[Me]).__webglTexture;t.bindFramebuffer(i.FRAMEBUFFER,de.__webglFramebuffer),i.framebufferTexture2D(i.DRAW_FRAMEBUFFER,i.COLOR_ATTACHMENT0+Me,i.TEXTURE_2D,Fe,0)}t.bindFramebuffer(i.DRAW_FRAMEBUFFER,de.__webglMultisampledFramebuffer)}}function Te(M){return Math.min(r.maxSamples,M.samples)}function fe(M){let b=n.get(M);return o&&M.samples>0&&e.has("WEBGL_multisampled_render_to_texture")===!0&&b.__useRenderToTexture!==!1}function Qe(M){let b=s.render.frame;d.get(M)!==b&&(d.set(M,b),M.update())}function Ie(M,b){let U=M.colorSpace,te=M.format,Z=M.type;return M.isCompressedTexture===!0||M.isVideoTexture===!0||M.format===js||U!==sn&&U!==Kt&&(je.getTransfer(U)===et?o===!1?e.has("EXT_sRGB")===!0&&te===yt?(M.format=js,M.minFilter=gt,M.generateMipmaps=!1):b=xa.sRGBToLinear(b):(te!==yt||Z!==Jt)&&console.warn("THREE.WebGLTextures: sRGB encoded textures have to use RGBAFormat and UnsignedByteType."):console.error("THREE.WebGLTextures: Unsupported texture color space:",U)),b}this.allocateTextureUnit=L,this.resetTextureUnits=$,this.setTexture2D=V,this.setTexture2DArray=Y,this.setTexture3D=X,this.setTextureCube=q,this.rebindTextures=We,this.setupRenderTarget=k,this.updateRenderTargetMipmap=pt,this.updateMultisampleRenderTarget=Ee,this.setupDepthRenderbuffer=_e,this.setupFrameBufferTexture=ge,this.useMultisampledRTT=fe}function b0(i,e,t){let n=t.isWebGL2;function r(a,s=Kt){let o,l=je.getTransfer(s);if(a===Jt)return i.UNSIGNED_BYTE;if(a===ed)return i.UNSIGNED_SHORT_4_4_4_4;if(a===td)return i.UNSIGNED_SHORT_5_5_5_1;if(a===Qh)return i.BYTE;if(a===ep)return i.SHORT;if(a===Ro)return i.UNSIGNED_SHORT;if(a===Qc)return i.INT;if(a===Pn)return i.UNSIGNED_INT;if(a===Fn)return i.FLOAT;if(a===ur)return n?i.HALF_FLOAT:(o=e.get("OES_texture_half_float"),o!==null?o.HALF_FLOAT_OES:null);if(a===tp)return i.ALPHA;if(a===yt)return i.RGBA;if(a===np)return i.LUMINANCE;if(a===ip)return i.LUMINANCE_ALPHA;if(a===ni)return i.DEPTH_COMPONENT;if(a===Wi)return i.DEPTH_STENCIL;if(a===js)return o=e.get("EXT_sRGB"),o!==null?o.SRGB_ALPHA_EXT:null;if(a===Bo)return i.RED;if(a===nd)return i.RED_INTEGER;if(a===rp)return i.RG;if(a===id)return i.RG_INTEGER;if(a===rd)return i.RGBA_INTEGER;if(a===ms||a===fs||a===xs||a===gs)if(l===et)if(o=e.get("WEBGL_compressed_texture_s3tc_srgb"),o!==null){if(a===ms)return o.COMPRESSED_SRGB_S3TC_DXT1_EXT;if(a===fs)return o.COMPRESSED_SRGB_ALPHA_S3TC_DXT1_EXT;if(a===xs)return o.COMPRESSED_SRGB_ALPHA_S3TC_DXT3_EXT;if(a===gs)return o.COMPRESSED_SRGB_ALPHA_S3TC_DXT5_EXT}else return null;else if(o=e.get("WEBGL_compressed_texture_s3tc"),o!==null){if(a===ms)return o.COMPRESSED_RGB_S3TC_DXT1_EXT;if(a===fs)return o.COMPRESSED_RGBA_S3TC_DXT1_EXT;if(a===xs)return o.COMPRESSED_RGBA_S3TC_DXT3_EXT;if(a===gs)return o.COMPRESSED_RGBA_S3TC_DXT5_EXT}else return null;if(a===Tl||a===Rl||a===Bl||a===Ll)if(o=e.get("WEBGL_compressed_texture_pvrtc"),o!==null){if(a===Tl)return o.COMPRESSED_RGB_PVRTC_4BPPV1_IMG;if(a===Rl)return o.COMPRESSED_RGB_PVRTC_2BPPV1_IMG;if(a===Bl)return o.COMPRESSED_RGBA_PVRTC_4BPPV1_IMG;if(a===Ll)return o.COMPRESSED_RGBA_PVRTC_2BPPV1_IMG}else return null;if(a===ad)return o=e.get("WEBGL_compressed_texture_etc1"),o!==null?o.COMPRESSED_RGB_ETC1_WEBGL:null;if(a===Dl||a===Il)if(o=e.get("WEBGL_compressed_texture_etc"),o!==null){if(a===Dl)return l===et?o.COMPRESSED_SRGB8_ETC2:o.COMPRESSED_RGB8_ETC2;if(a===Il)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ETC2_EAC:o.COMPRESSED_RGBA8_ETC2_EAC}else return null;if(a===Pl||a===Fl||a===Nl||a===kl||a===Ul||a===Ol||a===Hl||a===Gl||a===zl||a===Vl||a===Wl||a===ql||a===Xl||a===$l)if(o=e.get("WEBGL_compressed_texture_astc"),o!==null){if(a===Pl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_4x4_KHR:o.COMPRESSED_RGBA_ASTC_4x4_KHR;if(a===Fl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_5x4_KHR:o.COMPRESSED_RGBA_ASTC_5x4_KHR;if(a===Nl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_5x5_KHR:o.COMPRESSED_RGBA_ASTC_5x5_KHR;if(a===kl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_6x5_KHR:o.COMPRESSED_RGBA_ASTC_6x5_KHR;if(a===Ul)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_6x6_KHR:o.COMPRESSED_RGBA_ASTC_6x6_KHR;if(a===Ol)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_8x5_KHR:o.COMPRESSED_RGBA_ASTC_8x5_KHR;if(a===Hl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_8x6_KHR:o.COMPRESSED_RGBA_ASTC_8x6_KHR;if(a===Gl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_8x8_KHR:o.COMPRESSED_RGBA_ASTC_8x8_KHR;if(a===zl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_10x5_KHR:o.COMPRESSED_RGBA_ASTC_10x5_KHR;if(a===Vl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_10x6_KHR:o.COMPRESSED_RGBA_ASTC_10x6_KHR;if(a===Wl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_10x8_KHR:o.COMPRESSED_RGBA_ASTC_10x8_KHR;if(a===ql)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_10x10_KHR:o.COMPRESSED_RGBA_ASTC_10x10_KHR;if(a===Xl)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_12x10_KHR:o.COMPRESSED_RGBA_ASTC_12x10_KHR;if(a===$l)return l===et?o.COMPRESSED_SRGB8_ALPHA8_ASTC_12x12_KHR:o.COMPRESSED_RGBA_ASTC_12x12_KHR}else return null;if(a===ys||a===Yl||a===jl)if(o=e.get("EXT_texture_compression_bptc"),o!==null){if(a===ys)return l===et?o.COMPRESSED_SRGB_ALPHA_BPTC_UNORM_EXT:o.COMPRESSED_RGBA_BPTC_UNORM_EXT;if(a===Yl)return o.COMPRESSED_RGB_BPTC_SIGNED_FLOAT_EXT;if(a===jl)return o.COMPRESSED_RGB_BPTC_UNSIGNED_FLOAT_EXT}else return null;if(a===ap||a===Kl||a===Jl||a===Zl)if(o=e.get("EXT_texture_compression_rgtc"),o!==null){if(a===ys)return o.COMPRESSED_RED_RGTC1_EXT;if(a===Kl)return o.COMPRESSED_SIGNED_RED_RGTC1_EXT;if(a===Jl)return o.COMPRESSED_RED_GREEN_RGTC2_EXT;if(a===Zl)return o.COMPRESSED_SIGNED_RED_GREEN_RGTC2_EXT}else return null;return a===ti?n?i.UNSIGNED_INT_24_8:(o=e.get("WEBGL_depth_texture"),o!==null?o.UNSIGNED_INT_24_8_WEBGL:null):i[a]!==void 0?i[a]:null}return{convert:r}}var co=class extends It{constructor(e=[]){super(),this.isArrayCamera=!0,this.cameras=e}},Ot=class extends Ft{constructor(){super(),this.isGroup=!0,this.type="Group"}},S0={type:"move"},dr=class{constructor(){this._targetRay=null,this._grip=null,this._hand=null}getHandSpace(){return this._hand===null&&(this._hand=new Ot,this._hand.matrixAutoUpdate=!1,this._hand.visible=!1,this._hand.joints={},this._hand.inputState={pinching:!1}),this._hand}getTargetRaySpace(){return this._targetRay===null&&(this._targetRay=new Ot,this._targetRay.matrixAutoUpdate=!1,this._targetRay.visible=!1,this._targetRay.hasLinearVelocity=!1,this._targetRay.linearVelocity=new D,this._targetRay.hasAngularVelocity=!1,this._targetRay.angularVelocity=new D),this._targetRay}getGripSpace(){return this._grip===null&&(this._grip=new Ot,this._grip.matrixAutoUpdate=!1,this._grip.visible=!1,this._grip.hasLinearVelocity=!1,this._grip.linearVelocity=new D,this._grip.hasAngularVelocity=!1,this._grip.angularVelocity=new D),this._grip}dispatchEvent(e){return this._targetRay!==null&&this._targetRay.dispatchEvent(e),this._grip!==null&&this._grip.dispatchEvent(e),this._hand!==null&&this._hand.dispatchEvent(e),this}connect(e){if(e&&e.hand){let t=this._hand;if(t)for(let n of e.hand.values())this._getHandJoint(t,n)}return this.dispatchEvent({type:"connected",data:e}),this}disconnect(e){return this.dispatchEvent({type:"disconnected",data:e}),this._targetRay!==null&&(this._targetRay.visible=!1),this._grip!==null&&(this._grip.visible=!1),this._hand!==null&&(this._hand.visible=!1),this}update(e,t,n){let r=null,a=null,s=null,o=this._targetRay,l=this._grip,c=this._hand;if(e&&t.session.visibilityState!=="visible-blurred"){if(c&&e.hand){s=!0;for(let y of e.hand.values()){let f=t.getJointPose(y,n),m=this._getHandJoint(c,y);f!==null&&(m.matrix.fromArray(f.transform.matrix),m.matrix.decompose(m.position,m.rotation,m.scale),m.matrixWorldNeedsUpdate=!0,m.jointRadius=f.radius),m.visible=f!==null}let d=c.joints["index-finger-tip"],u=c.joints["thumb-tip"],h=d.position.distanceTo(u.position),p=.02,x=.005;c.inputState.pinching&&h>p+x?(c.inputState.pinching=!1,this.dispatchEvent({type:"pinchend",handedness:e.handedness,target:this})):!c.inputState.pinching&&h<=p-x&&(c.inputState.pinching=!0,this.dispatchEvent({type:"pinchstart",handedness:e.handedness,target:this}))}else l!==null&&e.gripSpace&&(a=t.getPose(e.gripSpace,n),a!==null&&(l.matrix.fromArray(a.transform.matrix),l.matrix.decompose(l.position,l.rotation,l.scale),l.matrixWorldNeedsUpdate=!0,a.linearVelocity?(l.hasLinearVelocity=!0,l.linearVelocity.copy(a.linearVelocity)):l.hasLinearVelocity=!1,a.angularVelocity?(l.hasAngularVelocity=!0,l.angularVelocity.copy(a.angularVelocity)):l.hasAngularVelocity=!1));o!==null&&(r=t.getPose(e.targetRaySpace,n),r===null&&a!==null&&(r=a),r!==null&&(o.matrix.fromArray(r.transform.matrix),o.matrix.decompose(o.position,o.rotation,o.scale),o.matrixWorldNeedsUpdate=!0,r.linearVelocity?(o.hasLinearVelocity=!0,o.linearVelocity.copy(r.linearVelocity)):o.hasLinearVelocity=!1,r.angularVelocity?(o.hasAngularVelocity=!0,o.angularVelocity.copy(r.angularVelocity)):o.hasAngularVelocity=!1,this.dispatchEvent(S0)))}return o!==null&&(o.visible=r!==null),l!==null&&(l.visible=a!==null),c!==null&&(c.visible=s!==null),this}_getHandJoint(e,t){if(e.joints[t.jointName]===void 0){let n=new Ot;n.matrixAutoUpdate=!1,n.visible=!1,e.joints[t.jointName]=n,e.add(n)}return e.joints[t.jointName]}},uo=class extends hn{constructor(e,t){super();let n=this,r=null,a=1,s=null,o="local-floor",l=1,c=null,d=null,u=null,h=null,p=null,x=null,y=t.getContextAttributes(),f=null,m=null,C=[],g=[],_=new Ae,R=null,A=new It;A.layers.enable(1),A.viewport=new bt;let w=new It;w.layers.enable(2),w.viewport=new bt;let I=[A,w],S=new co;S.layers.enable(1),S.layers.enable(2);let v=null,P=null;this.cameraAutoUpdate=!0,this.enabled=!1,this.isPresenting=!1,this.getController=function(W){let K=C[W];return K===void 0&&(K=new dr,C[W]=K),K.getTargetRaySpace()},this.getControllerGrip=function(W){let K=C[W];return K===void 0&&(K=new dr,C[W]=K),K.getGripSpace()},this.getHand=function(W){let K=C[W];return K===void 0&&(K=new dr,C[W]=K),K.getHandSpace()};function G(W){let K=g.indexOf(W.inputSource);if(K===-1)return;let ue=C[K];ue!==void 0&&(ue.update(W.inputSource,W.frame,c||s),ue.dispatchEvent({type:W.type,data:W.inputSource}))}function $(){r.removeEventListener("select",G),r.removeEventListener("selectstart",G),r.removeEventListener("selectend",G),r.removeEventListener("squeeze",G),r.removeEventListener("squeezestart",G),r.removeEventListener("squeezeend",G),r.removeEventListener("end",$),r.removeEventListener("inputsourceschange",L);for(let W=0;W<C.length;W++){let K=g[W];K!==null&&(g[W]=null,C[W].disconnect(K))}v=null,P=null,e.setRenderTarget(f),p=null,h=null,u=null,r=null,m=null,he.stop(),n.isPresenting=!1,e.setPixelRatio(R),e.setSize(_.width,_.height,!1),n.dispatchEvent({type:"sessionend"})}this.setFramebufferScaleFactor=function(W){a=W,n.isPresenting===!0&&console.warn("THREE.WebXRManager: Cannot change framebuffer scale while presenting.")},this.setReferenceSpaceType=function(W){o=W,n.isPresenting===!0&&console.warn("THREE.WebXRManager: Cannot change reference space type while presenting.")},this.getReferenceSpace=function(){return c||s},this.setReferenceSpace=function(W){c=W},this.getBaseLayer=function(){return h!==null?h:p},this.getBinding=function(){return u},this.getFrame=function(){return x},this.getSession=function(){return r},this.setSession=async function(W){if(r=W,r!==null){if(f=e.getRenderTarget(),r.addEventListener("select",G),r.addEventListener("selectstart",G),r.addEventListener("selectend",G),r.addEventListener("squeeze",G),r.addEventListener("squeezestart",G),r.addEventListener("squeezeend",G),r.addEventListener("end",$),r.addEventListener("inputsourceschange",L),y.xrCompatible!==!0&&await t.makeXRCompatible(),R=e.getPixelRatio(),e.getSize(_),r.renderState.layers===void 0||e.capabilities.isWebGL2===!1){let K={antialias:r.renderState.layers===void 0?y.antialias:!0,alpha:!0,depth:y.depth,stencil:y.stencil,framebufferScaleFactor:a};p=new XRWebGLLayer(r,t,K),r.updateRenderState({baseLayer:p}),e.setPixelRatio(1),e.setSize(p.framebufferWidth,p.framebufferHeight,!1),m=new on(p.framebufferWidth,p.framebufferHeight,{format:yt,type:Jt,colorSpace:e.outputColorSpace,stencilBuffer:y.stencil})}else{let K=null,ue=null,be=null;y.depth&&(be=y.stencil?t.DEPTH24_STENCIL8:t.DEPTH_COMPONENT24,K=y.stencil?Wi:ni,ue=y.stencil?ti:Pn);let ge={colorFormat:t.RGBA8,depthFormat:be,scaleFactor:a};u=new XRWebGLBinding(r,t),h=u.createProjectionLayer(ge),r.updateRenderState({layers:[h]}),e.setPixelRatio(1),e.setSize(h.textureWidth,h.textureHeight,!1),m=new on(h.textureWidth,h.textureHeight,{format:yt,type:Jt,depthTexture:new va(h.textureWidth,h.textureHeight,ue,void 0,void 0,void 0,void 0,void 0,void 0,K),stencilBuffer:y.stencil,colorSpace:e.outputColorSpace,samples:y.antialias?4:0});let Le=e.properties.get(m);Le.__ignoreDepthValues=h.ignoreDepthValues}m.isXRRenderTarget=!0,this.setFoveation(l),c=null,s=await r.requestReferenceSpace(o),he.setContext(r),he.start(),n.isPresenting=!0,n.dispatchEvent({type:"sessionstart"})}},this.getEnvironmentBlendMode=function(){if(r!==null)return r.environmentBlendMode};function L(W){for(let K=0;K<W.removed.length;K++){let ue=W.removed[K],be=g.indexOf(ue);be>=0&&(g[be]=null,C[be].disconnect(ue))}for(let K=0;K<W.added.length;K++){let ue=W.added[K],be=g.indexOf(ue);if(be===-1){for(let Le=0;Le<C.length;Le++)if(Le>=g.length){g.push(ue),be=Le;break}else if(g[Le]===null){g[Le]=ue,be=Le;break}if(be===-1)break}let ge=C[be];ge&&ge.connect(ue)}}let N=new D,V=new D;function Y(W,K,ue){N.setFromMatrixPosition(K.matrixWorld),V.setFromMatrixPosition(ue.matrixWorld);let be=N.distanceTo(V),ge=K.projectionMatrix.elements,Le=ue.projectionMatrix.elements,De=ge[14]/(ge[10]-1),_e=ge[14]/(ge[10]+1),We=(ge[9]+1)/ge[5],k=(ge[9]-1)/ge[5],pt=(ge[8]-1)/ge[0],Ee=(Le[8]+1)/Le[0],Te=De*pt,fe=De*Ee,Qe=be/(-pt+Ee),Ie=Qe*-pt;K.matrixWorld.decompose(W.position,W.quaternion,W.scale),W.translateX(Ie),W.translateZ(Qe),W.matrixWorld.compose(W.position,W.quaternion,W.scale),W.matrixWorldInverse.copy(W.matrixWorld).invert();let M=De+Qe,b=_e+Qe,U=Te-Ie,te=fe+(be-Ie),Z=We*_e/b*M,ee=k*_e/b*M;W.projectionMatrix.makePerspective(U,te,Z,ee,M,b),W.projectionMatrixInverse.copy(W.projectionMatrix).invert()}function X(W,K){K===null?W.matrixWorld.copy(W.matrix):W.matrixWorld.multiplyMatrices(K.matrixWorld,W.matrix),W.matrixWorldInverse.copy(W.matrixWorld).invert()}this.updateCamera=function(W){if(r===null)return;S.near=w.near=A.near=W.near,S.far=w.far=A.far=W.far,(v!==S.near||P!==S.far)&&(r.updateRenderState({depthNear:S.near,depthFar:S.far}),v=S.near,P=S.far);let K=W.parent,ue=S.cameras;X(S,K);for(let be=0;be<ue.length;be++)X(ue[be],K);ue.length===2?Y(S,A,w):S.projectionMatrix.copy(A.projectionMatrix),q(W,S,K)};function q(W,K,ue){ue===null?W.matrix.copy(K.matrixWorld):(W.matrix.copy(ue.matrixWorld),W.matrix.invert(),W.matrix.multiply(K.matrixWorld)),W.matrix.decompose(W.position,W.quaternion,W.scale),W.updateMatrixWorld(!0),W.projectionMatrix.copy(K.projectionMatrix),W.projectionMatrixInverse.copy(K.projectionMatrixInverse),W.isPerspectiveCamera&&(W.fov=hr*2*Math.atan(1/W.projectionMatrix.elements[5]),W.zoom=1)}this.getCamera=function(){return S},this.getFoveation=function(){if(!(h===null&&p===null))return l},this.setFoveation=function(W){l=W,h!==null&&(h.fixedFoveation=W),p!==null&&p.fixedFoveation!==void 0&&(p.fixedFoveation=W)};let Q=null;function ne(W,K){if(d=K.getViewerPose(c||s),x=K,d!==null){let ue=d.views;p!==null&&(e.setRenderTargetFramebuffer(m,p.framebuffer),e.setRenderTarget(m));let be=!1;ue.length!==S.cameras.length&&(S.cameras.length=0,be=!0);for(let ge=0;ge<ue.length;ge++){let Le=ue[ge],De=null;if(p!==null)De=p.getViewport(Le);else{let We=u.getViewSubImage(h,Le);De=We.viewport,ge===0&&(e.setRenderTargetTextures(m,We.colorTexture,h.ignoreDepthValues?void 0:We.depthStencilTexture),e.setRenderTarget(m))}let _e=I[ge];_e===void 0&&(_e=new It,_e.layers.enable(ge),_e.viewport=new bt,I[ge]=_e),_e.matrix.fromArray(Le.transform.matrix),_e.matrix.decompose(_e.position,_e.quaternion,_e.scale),_e.projectionMatrix.fromArray(Le.projectionMatrix),_e.projectionMatrixInverse.copy(_e.projectionMatrix).invert(),_e.viewport.set(De.x,De.y,De.width,De.height),ge===0&&(S.matrix.copy(_e.matrix),S.matrix.decompose(S.position,S.quaternion,S.scale)),be===!0&&S.cameras.push(_e)}}for(let ue=0;ue<C.length;ue++){let be=g[ue],ge=C[ue];be!==null&&ge!==void 0&&ge.update(be,K,c||s)}Q&&Q(W,K),K.detectedPlanes&&n.dispatchEvent({type:"planesdetected",data:K}),x=null}let he=new pd;he.setAnimationLoop(ne),this.setAnimationLoop=function(W){Q=W},this.dispose=function(){}}};function C0(i,e){function t(f,m){f.matrixAutoUpdate===!0&&f.updateMatrix(),m.value.copy(f.matrix)}function n(f,m){m.color.getRGB(f.fogColor.value,hd(i)),m.isFog?(f.fogNear.value=m.near,f.fogFar.value=m.far):m.isFogExp2&&(f.fogDensity.value=m.density)}function r(f,m,C,g,_){m.isMeshBasicMaterial||m.isMeshLambertMaterial?a(f,m):m.isMeshToonMaterial?(a(f,m),u(f,m)):m.isMeshPhongMaterial?(a(f,m),d(f,m)):m.isMeshStandardMaterial?(a(f,m),h(f,m),m.isMeshPhysicalMaterial&&p(f,m,_)):m.isMeshMatcapMaterial?(a(f,m),x(f,m)):m.isMeshDepthMaterial?a(f,m):m.isMeshDistanceMaterial?(a(f,m),y(f,m)):m.isMeshNormalMaterial?a(f,m):m.isLineBasicMaterial?(s(f,m),m.isLineDashedMaterial&&o(f,m)):m.isPointsMaterial?l(f,m,C,g):m.isSpriteMaterial?c(f,m):m.isShadowMaterial?(f.color.value.copy(m.color),f.opacity.value=m.opacity):m.isShaderMaterial&&(m.uniformsNeedUpdate=!1)}function a(f,m){f.opacity.value=m.opacity,m.color&&f.diffuse.value.copy(m.color),m.emissive&&f.emissive.value.copy(m.emissive).multiplyScalar(m.emissiveIntensity),m.map&&(f.map.value=m.map,t(m.map,f.mapTransform)),m.alphaMap&&(f.alphaMap.value=m.alphaMap,t(m.alphaMap,f.alphaMapTransform)),m.bumpMap&&(f.bumpMap.value=m.bumpMap,t(m.bumpMap,f.bumpMapTransform),f.bumpScale.value=m.bumpScale,m.side===Ht&&(f.bumpScale.value*=-1)),m.normalMap&&(f.normalMap.value=m.normalMap,t(m.normalMap,f.normalMapTransform),f.normalScale.value.copy(m.normalScale),m.side===Ht&&f.normalScale.value.negate()),m.displacementMap&&(f.displacementMap.value=m.displacementMap,t(m.displacementMap,f.displacementMapTransform),f.displacementScale.value=m.displacementScale,f.displacementBias.value=m.displacementBias),m.emissiveMap&&(f.emissiveMap.value=m.emissiveMap,t(m.emissiveMap,f.emissiveMapTransform)),m.specularMap&&(f.specularMap.value=m.specularMap,t(m.specularMap,f.specularMapTransform)),m.alphaTest>0&&(f.alphaTest.value=m.alphaTest);let C=e.get(m).envMap;if(C&&(f.envMap.value=C,f.flipEnvMap.value=C.isCubeTexture&&C.isRenderTargetTexture===!1?-1:1,f.reflectivity.value=m.reflectivity,f.ior.value=m.ior,f.refractionRatio.value=m.refractionRatio),m.lightMap){f.lightMap.value=m.lightMap;let g=i._useLegacyLights===!0?Math.PI:1;f.lightMapIntensity.value=m.lightMapIntensity*g,t(m.lightMap,f.lightMapTransform)}m.aoMap&&(f.aoMap.value=m.aoMap,f.aoMapIntensity.value=m.aoMapIntensity,t(m.aoMap,f.aoMapTransform))}function s(f,m){f.diffuse.value.copy(m.color),f.opacity.value=m.opacity,m.map&&(f.map.value=m.map,t(m.map,f.mapTransform))}function o(f,m){f.dashSize.value=m.dashSize,f.totalSize.value=m.dashSize+m.gapSize,f.scale.value=m.scale}function l(f,m,C,g){f.diffuse.value.copy(m.color),f.opacity.value=m.opacity,f.size.value=m.size*C,f.scale.value=g*.5,m.map&&(f.map.value=m.map,t(m.map,f.uvTransform)),m.alphaMap&&(f.alphaMap.value=m.alphaMap,t(m.alphaMap,f.alphaMapTransform)),m.alphaTest>0&&(f.alphaTest.value=m.alphaTest)}function c(f,m){f.diffuse.value.copy(m.color),f.opacity.value=m.opacity,f.rotation.value=m.rotation,m.map&&(f.map.value=m.map,t(m.map,f.mapTransform)),m.alphaMap&&(f.alphaMap.value=m.alphaMap,t(m.alphaMap,f.alphaMapTransform)),m.alphaTest>0&&(f.alphaTest.value=m.alphaTest)}function d(f,m){f.specular.value.copy(m.specular),f.shininess.value=Math.max(m.shininess,1e-4)}function u(f,m){m.gradientMap&&(f.gradientMap.value=m.gradientMap)}function h(f,m){f.metalness.value=m.metalness,m.metalnessMap&&(f.metalnessMap.value=m.metalnessMap,t(m.metalnessMap,f.metalnessMapTransform)),f.roughness.value=m.roughness,m.roughnessMap&&(f.roughnessMap.value=m.roughnessMap,t(m.roughnessMap,f.roughnessMapTransform)),e.get(m).envMap&&(f.envMapIntensity.value=m.envMapIntensity)}function p(f,m,C){f.ior.value=m.ior,m.sheen>0&&(f.sheenColor.value.copy(m.sheenColor).multiplyScalar(m.sheen),f.sheenRoughness.value=m.sheenRoughness,m.sheenColorMap&&(f.sheenColorMap.value=m.sheenColorMap,t(m.sheenColorMap,f.sheenColorMapTransform)),m.sheenRoughnessMap&&(f.sheenRoughnessMap.value=m.sheenRoughnessMap,t(m.sheenRoughnessMap,f.sheenRoughnessMapTransform))),m.clearcoat>0&&(f.clearcoat.value=m.clearcoat,f.clearcoatRoughness.value=m.clearcoatRoughness,m.clearcoatMap&&(f.clearcoatMap.value=m.clearcoatMap,t(m.clearcoatMap,f.clearcoatMapTransform)),m.clearcoatRoughnessMap&&(f.clearcoatRoughnessMap.value=m.clearcoatRoughnessMap,t(m.clearcoatRoughnessMap,f.clearcoatRoughnessMapTransform)),m.clearcoatNormalMap&&(f.clearcoatNormalMap.value=m.clearcoatNormalMap,t(m.clearcoatNormalMap,f.clearcoatNormalMapTransform),f.clearcoatNormalScale.value.copy(m.clearcoatNormalScale),m.side===Ht&&f.clearcoatNormalScale.value.negate())),m.iridescence>0&&(f.iridescence.value=m.iridescence,f.iridescenceIOR.value=m.iridescenceIOR,f.iridescenceThicknessMinimum.value=m.iridescenceThicknessRange[0],f.iridescenceThicknessMaximum.value=m.iridescenceThicknessRange[1],m.iridescenceMap&&(f.iridescenceMap.value=m.iridescenceMap,t(m.iridescenceMap,f.iridescenceMapTransform)),m.iridescenceThicknessMap&&(f.iridescenceThicknessMap.value=m.iridescenceThicknessMap,t(m.iridescenceThicknessMap,f.iridescenceThicknessMapTransform))),m.transmission>0&&(f.transmission.value=m.transmission,f.transmissionSamplerMap.value=C.texture,f.transmissionSamplerSize.value.set(C.width,C.height),m.transmissionMap&&(f.transmissionMap.value=m.transmissionMap,t(m.transmissionMap,f.transmissionMapTransform)),f.thickness.value=m.thickness,m.thicknessMap&&(f.thicknessMap.value=m.thicknessMap,t(m.thicknessMap,f.thicknessMapTransform)),f.attenuationDistance.value=m.attenuationDistance,f.attenuationColor.value.copy(m.attenuationColor)),m.anisotropy>0&&(f.anisotropyVector.value.set(m.anisotropy*Math.cos(m.anisotropyRotation),m.anisotropy*Math.sin(m.anisotropyRotation)),m.anisotropyMap&&(f.anisotropyMap.value=m.anisotropyMap,t(m.anisotropyMap,f.anisotropyMapTransform))),f.specularIntensity.value=m.specularIntensity,f.specularColor.value.copy(m.specularColor),m.specularColorMap&&(f.specularColorMap.value=m.specularColorMap,t(m.specularColorMap,f.specularColorMapTransform)),m.specularIntensityMap&&(f.specularIntensityMap.value=m.specularIntensityMap,t(m.specularIntensityMap,f.specularIntensityMapTransform))}function x(f,m){m.matcap&&(f.matcap.value=m.matcap)}function y(f,m){let C=e.get(m).light;f.referencePosition.value.setFromMatrixPosition(C.matrixWorld),f.nearDistance.value=C.shadow.camera.near,f.farDistance.value=C.shadow.camera.far}return{refreshFogUniforms:n,refreshMaterialUniforms:r}}function E0(i,e,t,n){let r={},a={},s=[],o=t.isWebGL2?i.getParameter(i.MAX_UNIFORM_BUFFER_BINDINGS):0;function l(C,g){let _=g.program;n.uniformBlockBinding(C,_)}function c(C,g){let _=r[C.id];_===void 0&&(x(C),_=d(C),r[C.id]=_,C.addEventListener("dispose",f));let R=g.program;n.updateUBOMapping(C,R);let A=e.render.frame;a[C.id]!==A&&(h(C),a[C.id]=A)}function d(C){let g=u();C.__bindingPointIndex=g;let _=i.createBuffer(),R=C.__size,A=C.usage;return i.bindBuffer(i.UNIFORM_BUFFER,_),i.bufferData(i.UNIFORM_BUFFER,R,A),i.bindBuffer(i.UNIFORM_BUFFER,null),i.bindBufferBase(i.UNIFORM_BUFFER,g,_),_}function u(){for(let C=0;C<o;C++)if(s.indexOf(C)===-1)return s.push(C),C;return console.error("THREE.WebGLRenderer: Maximum number of simultaneously usable uniforms groups reached."),0}function h(C){let g=r[C.id],_=C.uniforms,R=C.__cache;i.bindBuffer(i.UNIFORM_BUFFER,g);for(let A=0,w=_.length;A<w;A++){let I=Array.isArray(_[A])?_[A]:[_[A]];for(let S=0,v=I.length;S<v;S++){let P=I[S];if(p(P,A,S,R)===!0){let G=P.__offset,$=Array.isArray(P.value)?P.value:[P.value],L=0;for(let N=0;N<$.length;N++){let V=$[N],Y=y(V);typeof V=="number"||typeof V=="boolean"?(P.__data[0]=V,i.bufferSubData(i.UNIFORM_BUFFER,G+L,P.__data)):V.isMatrix3?(P.__data[0]=V.elements[0],P.__data[1]=V.elements[1],P.__data[2]=V.elements[2],P.__data[3]=0,P.__data[4]=V.elements[3],P.__data[5]=V.elements[4],P.__data[6]=V.elements[5],P.__data[7]=0,P.__data[8]=V.elements[6],P.__data[9]=V.elements[7],P.__data[10]=V.elements[8],P.__data[11]=0):(V.toArray(P.__data,L),L+=Y.storage/Float32Array.BYTES_PER_ELEMENT)}i.bufferSubData(i.UNIFORM_BUFFER,G,P.__data)}}}i.bindBuffer(i.UNIFORM_BUFFER,null)}function p(C,g,_,R){let A=C.value,w=g+"_"+_;if(R[w]===void 0)return typeof A=="number"||typeof A=="boolean"?R[w]=A:R[w]=A.clone(),!0;{let I=R[w];if(typeof A=="number"||typeof A=="boolean"){if(I!==A)return R[w]=A,!0}else if(I.equals(A)===!1)return I.copy(A),!0}return!1}function x(C){let g=C.uniforms,_=0,R=16;for(let w=0,I=g.length;w<I;w++){let S=Array.isArray(g[w])?g[w]:[g[w]];for(let v=0,P=S.length;v<P;v++){let G=S[v],$=Array.isArray(G.value)?G.value:[G.value];for(let L=0,N=$.length;L<N;L++){let V=$[L],Y=y(V),X=_%R;X!==0&&R-X<Y.boundary&&(_+=R-X),G.__data=new Float32Array(Y.storage/Float32Array.BYTES_PER_ELEMENT),G.__offset=_,_+=Y.storage}}}let A=_%R;return A>0&&(_+=R-A),C.__size=_,C.__cache={},this}function y(C){let g={boundary:0,storage:0};return typeof C=="number"||typeof C=="boolean"?(g.boundary=4,g.storage=4):C.isVector2?(g.boundary=8,g.storage=8):C.isVector3||C.isColor?(g.boundary=16,g.storage=12):C.isVector4?(g.boundary=16,g.storage=16):C.isMatrix3?(g.boundary=48,g.storage=48):C.isMatrix4?(g.boundary=64,g.storage=64):C.isTexture?console.warn("THREE.WebGLRenderer: Texture samplers can not be part of an uniforms group."):console.warn("THREE.WebGLRenderer: Unsupported uniform value type.",C),g}function f(C){let g=C.target;g.removeEventListener("dispose",f);let _=s.indexOf(g.__bindingPointIndex);s.splice(_,1),i.deleteBuffer(r[g.id]),delete r[g.id],delete a[g.id]}function m(){for(let C in r)i.deleteBuffer(r[C]);s=[],r={},a={}}return{bind:l,update:c,dispose:m}}var gr=class{constructor(e={}){let{canvas:t=Bp(),context:n=null,depth:r=!0,stencil:a=!0,alpha:s=!1,antialias:o=!1,premultipliedAlpha:l=!0,preserveDrawingBuffer:c=!1,powerPreference:d="default",failIfMajorPerformanceCaveat:u=!1}=e;this.isWebGLRenderer=!0;let h;n!==null?h=n.getContextAttributes().alpha:h=s;let p=new Uint32Array(4),x=new Int32Array(4),y=null,f=null,m=[],C=[];this.domElement=t,this.debug={checkShaderErrors:!0,onShaderError:null},this.autoClear=!0,this.autoClearColor=!0,this.autoClearDepth=!0,this.autoClearStencil=!0,this.sortObjects=!0,this.clippingPlanes=[],this.localClippingEnabled=!1,this._outputColorSpace=St,this._useLegacyLights=!1,this.toneMapping=kn,this.toneMappingExposure=1;let g=this,_=!1,R=0,A=0,w=null,I=-1,S=null,v=new bt,P=new bt,G=null,$=new Ge(0),L=0,N=t.width,V=t.height,Y=1,X=null,q=null,Q=new bt(0,0,N,V),ne=new bt(0,0,N,V),he=!1,W=new fr,K=!1,ue=!1,be=null,ge=new Ke,Le=new Ae,De=new D,_e={background:null,fog:null,environment:null,overrideMaterial:null,isScene:!0};function We(){return w===null?Y:1}let k=n;function pt(E,F){for(let H=0;H<E.length;H++){let z=E[H],O=t.getContext(z,F);if(O!==null)return O}return null}try{let E={alpha:!0,depth:r,stencil:a,antialias:o,premultipliedAlpha:l,preserveDrawingBuffer:c,powerPreference:d,failIfMajorPerformanceCaveat:u};if("setAttribute"in t&&t.setAttribute("data-engine",`three.js r${Ao}`),t.addEventListener("webglcontextlost",se,!1),t.addEventListener("webglcontextrestored",B,!1),t.addEventListener("webglcontextcreationerror",re,!1),k===null){let F=["webgl2","webgl","experimental-webgl"];if(g.isWebGL1Renderer===!0&&F.shift(),k=pt(F,E),k===null)throw pt(F)?new Error("Error creating WebGL context with your selected attributes."):new Error("Error creating WebGL context.")}typeof WebGLRenderingContext<"u"&&k instanceof WebGLRenderingContext&&console.warn("THREE.WebGLRenderer: WebGL 1 support was deprecated in r153 and will be removed in r163."),k.getShaderPrecisionFormat===void 0&&(k.getShaderPrecisionFormat=function(){return{rangeMin:1,rangeMax:1,precision:1}})}catch(E){throw console.error("THREE.WebGLRenderer: "+E.message),E}let Ee,Te,fe,Qe,Ie,M,b,U,te,Z,ee,xe,de,me,Me,Fe,J,qe,T,j,oe,ie,ye,ze;function Xe(){Ee=new Gx(k),Te=new Fx(k,Ee,e),Ee.init(Te),ie=new b0(k,Ee,Te),fe=new g0(k,Ee,Te),Qe=new Wx(k),Ie=new a0,M=new y0(k,Ee,fe,Ie,Te,ie,Qe),b=new kx(g),U=new Hx(g),te=new Jp(k,Te),ye=new Ix(k,Ee,te,Te),Z=new zx(k,te,Qe,ye),ee=new Yx(k,Z,te,Qe),T=new $x(k,Te,M),Fe=new Nx(Ie),xe=new r0(g,b,U,Ee,Te,ye,Fe),de=new C0(g,Ie),me=new o0,Me=new p0(Ee,Te),qe=new Dx(g,b,U,fe,ee,h,l),J=new x0(g,ee,Te),ze=new E0(k,Qe,Te,fe),j=new Px(k,Ee,Qe,Te),oe=new Vx(k,Ee,Qe,Te),Qe.programs=xe.programs,g.capabilities=Te,g.extensions=Ee,g.properties=Ie,g.renderLists=me,g.shadowMap=J,g.state=fe,g.info=Qe}Xe();let Oe=new uo(g,k);this.xr=Oe,this.getContext=function(){return k},this.getContextAttributes=function(){return k.getContextAttributes()},this.forceContextLoss=function(){let E=Ee.get("WEBGL_lose_context");E&&E.loseContext()},this.forceContextRestore=function(){let E=Ee.get("WEBGL_lose_context");E&&E.restoreContext()},this.getPixelRatio=function(){return Y},this.setPixelRatio=function(E){E!==void 0&&(Y=E,this.setSize(N,V,!1))},this.getSize=function(E){return E.set(N,V)},this.setSize=function(E,F,H=!0){if(Oe.isPresenting){console.warn("THREE.WebGLRenderer: Can't change size while VR device is presenting.");return}N=E,V=F,t.width=Math.floor(E*Y),t.height=Math.floor(F*Y),H===!0&&(t.style.width=E+"px",t.style.height=F+"px"),this.setViewport(0,0,E,F)},this.getDrawingBufferSize=function(E){return E.set(N*Y,V*Y).floor()},this.setDrawingBufferSize=function(E,F,H){N=E,V=F,Y=H,t.width=Math.floor(E*H),t.height=Math.floor(F*H),this.setViewport(0,0,E,F)},this.getCurrentViewport=function(E){return E.copy(v)},this.getViewport=function(E){return E.copy(Q)},this.setViewport=function(E,F,H,z){E.isVector4?Q.set(E.x,E.y,E.z,E.w):Q.set(E,F,H,z),fe.viewport(v.copy(Q).multiplyScalar(Y).floor())},this.getScissor=function(E){return E.copy(ne)},this.setScissor=function(E,F,H,z){E.isVector4?ne.set(E.x,E.y,E.z,E.w):ne.set(E,F,H,z),fe.scissor(P.copy(ne).multiplyScalar(Y).floor())},this.getScissorTest=function(){return he},this.setScissorTest=function(E){fe.setScissorTest(he=E)},this.setOpaqueSort=function(E){X=E},this.setTransparentSort=function(E){q=E},this.getClearColor=function(E){return E.copy(qe.getClearColor())},this.setClearColor=function(){qe.setClearColor.apply(qe,arguments)},this.getClearAlpha=function(){return qe.getClearAlpha()},this.setClearAlpha=function(){qe.setClearAlpha.apply(qe,arguments)},this.clear=function(E=!0,F=!0,H=!0){let z=0;if(E){let O=!1;if(w!==null){let pe=w.texture.format;O=pe===rd||pe===id||pe===nd}if(O){let pe=w.texture.type,Ce=pe===Jt||pe===Pn||pe===Ro||pe===ti||pe===ed||pe===td,we=qe.getClearColor(),Re=qe.getClearAlpha(),He=we.r,Pe=we.g,Ne=we.b;Ce?(p[0]=He,p[1]=Pe,p[2]=Ne,p[3]=Re,k.clearBufferuiv(k.COLOR,0,p)):(x[0]=He,x[1]=Pe,x[2]=Ne,x[3]=Re,k.clearBufferiv(k.COLOR,0,x))}else z|=k.COLOR_BUFFER_BIT}F&&(z|=k.DEPTH_BUFFER_BIT),H&&(z|=k.STENCIL_BUFFER_BIT,this.state.buffers.stencil.setMask(4294967295)),k.clear(z)},this.clearColor=function(){this.clear(!0,!1,!1)},this.clearDepth=function(){this.clear(!1,!0,!1)},this.clearStencil=function(){this.clear(!1,!1,!0)},this.dispose=function(){t.removeEventListener("webglcontextlost",se,!1),t.removeEventListener("webglcontextrestored",B,!1),t.removeEventListener("webglcontextcreationerror",re,!1),me.dispose(),Me.dispose(),Ie.dispose(),b.dispose(),U.dispose(),ee.dispose(),ye.dispose(),ze.dispose(),xe.dispose(),Oe.dispose(),Oe.removeEventListener("sessionstart",Rt),Oe.removeEventListener("sessionend",Ze),be&&(be.dispose(),be=null),Bt.stop()};function se(E){E.preventDefault(),console.log("THREE.WebGLRenderer: Context Lost."),_=!0}function B(){console.log("THREE.WebGLRenderer: Context Restored."),_=!1;let E=Qe.autoReset,F=J.enabled,H=J.autoUpdate,z=J.needsUpdate,O=J.type;Xe(),Qe.autoReset=E,J.enabled=F,J.autoUpdate=H,J.needsUpdate=z,J.type=O}function re(E){console.error("THREE.WebGLRenderer: A WebGL context could not be created. Reason: ",E.statusMessage)}function ae(E){let F=E.target;F.removeEventListener("dispose",ae),ve(F)}function ve(E){Se(E),Ie.remove(E)}function Se(E){let F=Ie.get(E).programs;F!==void 0&&(F.forEach(function(H){xe.releaseProgram(H)}),E.isShaderMaterial&&xe.releaseShaderCache(E))}this.renderBufferDirect=function(E,F,H,z,O,pe){F===null&&(F=_e);let Ce=O.isMesh&&O.matrixWorld.determinant()<0,we=mh(E,F,H,z,O);fe.setMaterial(z,Ce);let Re=H.index,He=1;if(z.wireframe===!0){if(Re=Z.getWireframeAttribute(H),Re===void 0)return;He=2}let Pe=H.drawRange,Ne=H.attributes.position,ct=Pe.start*He,Vt=(Pe.start+Pe.count)*He;pe!==null&&(ct=Math.max(ct,pe.start*He),Vt=Math.min(Vt,(pe.start+pe.count)*He)),Re!==null?(ct=Math.max(ct,0),Vt=Math.min(Vt,Re.count)):Ne!=null&&(ct=Math.max(ct,0),Vt=Math.min(Vt,Ne.count));let ft=Vt-ct;if(ft<0||ft===1/0)return;ye.setup(O,z,we,H,Re);let xn,at=j;if(Re!==null&&(xn=te.get(Re),at=oe,at.setIndex(xn)),O.isMesh)z.wireframe===!0?(fe.setLineWidth(z.wireframeLinewidth*We()),at.setMode(k.LINES)):at.setMode(k.TRIANGLES);else if(O.isLine){let Ve=z.linewidth;Ve===void 0&&(Ve=1),fe.setLineWidth(Ve*We()),O.isLineSegments?at.setMode(k.LINES):O.isLineLoop?at.setMode(k.LINE_LOOP):at.setMode(k.LINE_STRIP)}else O.isPoints?at.setMode(k.POINTS):O.isSprite&&at.setMode(k.TRIANGLES);if(O.isBatchedMesh)at.renderMultiDraw(O._multiDrawStarts,O._multiDrawCounts,O._multiDrawCount);else if(O.isInstancedMesh)at.renderInstances(ct,ft,O.count);else if(H.isInstancedBufferGeometry){let Ve=H._maxInstanceCount!==void 0?H._maxInstanceCount:1/0,cs=Math.min(H.instanceCount,Ve);at.renderInstances(ct,ft,cs)}else at.render(ct,ft)};function $e(E,F,H){E.transparent===!0&&E.side===Ut&&E.forceSinglePass===!1?(E.side=Ht,E.needsUpdate=!0,Pr(E,F,H),E.side=Un,E.needsUpdate=!0,Pr(E,F,H),E.side=Ut):Pr(E,F,H)}this.compile=function(E,F,H=null){H===null&&(H=E),f=Me.get(H),f.init(),C.push(f),H.traverseVisible(function(O){O.isLight&&O.layers.test(F.layers)&&(f.pushLight(O),O.castShadow&&f.pushShadow(O))}),E!==H&&E.traverseVisible(function(O){O.isLight&&O.layers.test(F.layers)&&(f.pushLight(O),O.castShadow&&f.pushShadow(O))}),f.setupLights(g._useLegacyLights);let z=new Set;return E.traverse(function(O){let pe=O.material;if(pe)if(Array.isArray(pe))for(let Ce=0;Ce<pe.length;Ce++){let we=pe[Ce];$e(we,H,O),z.add(we)}else $e(pe,H,O),z.add(pe)}),C.pop(),f=null,z},this.compileAsync=function(E,F,H=null){let z=this.compile(E,F,H);return new Promise(O=>{function pe(){if(z.forEach(function(Ce){Ie.get(Ce).currentProgram.isReady()&&z.delete(Ce)}),z.size===0){O(E);return}setTimeout(pe,10)}Ee.get("KHR_parallel_shader_compile")!==null?pe():setTimeout(pe,10)})};let Ye=null;function mt(E){Ye&&Ye(E)}function Rt(){Bt.stop()}function Ze(){Bt.start()}let Bt=new pd;Bt.setAnimationLoop(mt),typeof self<"u"&&Bt.setContext(self),this.setAnimationLoop=function(E){Ye=E,Oe.setAnimationLoop(E),E===null?Bt.stop():Bt.start()},Oe.addEventListener("sessionstart",Rt),Oe.addEventListener("sessionend",Ze),this.render=function(E,F){if(F!==void 0&&F.isCamera!==!0){console.error("THREE.WebGLRenderer.render: camera is not an instance of THREE.Camera.");return}if(_===!0)return;E.matrixWorldAutoUpdate===!0&&E.updateMatrixWorld(),F.parent===null&&F.matrixWorldAutoUpdate===!0&&F.updateMatrixWorld(),Oe.enabled===!0&&Oe.isPresenting===!0&&(Oe.cameraAutoUpdate===!0&&Oe.updateCamera(F),F=Oe.getCamera()),E.isScene===!0&&E.onBeforeRender(g,E,F,w),f=Me.get(E,C.length),f.init(),C.push(f),ge.multiplyMatrices(F.projectionMatrix,F.matrixWorldInverse),W.setFromProjectionMatrix(ge),ue=this.localClippingEnabled,K=Fe.init(this.clippingPlanes,ue),y=me.get(E,m.length),y.init(),m.push(y),dn(E,F,0,g.sortObjects),y.finish(),g.sortObjects===!0&&y.sort(X,q),this.info.render.frame++,K===!0&&Fe.beginShadows();let H=f.state.shadowsArray;if(J.render(H,E,F),K===!0&&Fe.endShadows(),this.info.autoReset===!0&&this.info.reset(),qe.render(y,E),f.setupLights(g._useLegacyLights),F.isArrayCamera){let z=F.cameras;for(let O=0,pe=z.length;O<pe;O++){let Ce=z[O];xl(y,E,Ce,Ce.viewport)}}else xl(y,E,F);w!==null&&(M.updateMultisampleRenderTarget(w),M.updateRenderTargetMipmap(w)),E.isScene===!0&&E.onAfterRender(g,E,F),ye.resetDefaultState(),I=-1,S=null,C.pop(),C.length>0?f=C[C.length-1]:f=null,m.pop(),m.length>0?y=m[m.length-1]:y=null};function dn(E,F,H,z){if(E.visible===!1)return;if(E.layers.test(F.layers)){if(E.isGroup)H=E.renderOrder;else if(E.isLOD)E.autoUpdate===!0&&E.update(F);else if(E.isLight)f.pushLight(E),E.castShadow&&f.pushShadow(E);else if(E.isSprite){if(!E.frustumCulled||W.intersectsSprite(E)){z&&De.setFromMatrixPosition(E.matrixWorld).applyMatrix4(ge);let Ce=ee.update(E),we=E.material;we.visible&&y.push(E,Ce,we,H,De.z,null)}}else if((E.isMesh||E.isLine||E.isPoints)&&(!E.frustumCulled||W.intersectsObject(E))){let Ce=ee.update(E),we=E.material;if(z&&(E.boundingSphere!==void 0?(E.boundingSphere===null&&E.computeBoundingSphere(),De.copy(E.boundingSphere.center)):(Ce.boundingSphere===null&&Ce.computeBoundingSphere(),De.copy(Ce.boundingSphere.center)),De.applyMatrix4(E.matrixWorld).applyMatrix4(ge)),Array.isArray(we)){let Re=Ce.groups;for(let He=0,Pe=Re.length;He<Pe;He++){let Ne=Re[He],ct=we[Ne.materialIndex];ct&&ct.visible&&y.push(E,Ce,ct,H,De.z,Ne)}}else we.visible&&y.push(E,Ce,we,H,De.z,null)}}let pe=E.children;for(let Ce=0,we=pe.length;Ce<we;Ce++)dn(pe[Ce],F,H,z)}function xl(E,F,H,z){let O=E.opaque,pe=E.transmissive,Ce=E.transparent;f.setupLightsView(H),K===!0&&Fe.setGlobalState(g.clippingPlanes,H),pe.length>0&&ph(O,pe,F,H),z&&fe.viewport(v.copy(z)),O.length>0&&Ir(O,F,H),pe.length>0&&Ir(pe,F,H),Ce.length>0&&Ir(Ce,F,H),fe.buffers.depth.setTest(!0),fe.buffers.depth.setMask(!0),fe.buffers.color.setMask(!0),fe.setPolygonOffset(!1)}function ph(E,F,H,z){if((H.isScene===!0?H.overrideMaterial:null)!==null)return;let pe=Te.isWebGL2;be===null&&(be=new on(1,1,{generateMipmaps:!0,type:Ee.has("EXT_color_buffer_half_float")?ur:Jt,minFilter:ri,samples:pe?4:0})),g.getDrawingBufferSize(Le),pe?be.setSize(Le.x,Le.y):be.setSize(ma(Le.x),ma(Le.y));let Ce=g.getRenderTarget();g.setRenderTarget(be),g.getClearColor($),L=g.getClearAlpha(),L<1&&g.setClearColor(16777215,.5),g.clear();let we=g.toneMapping;g.toneMapping=kn,Ir(E,H,z),M.updateMultisampleRenderTarget(be),M.updateRenderTargetMipmap(be);let Re=!1;for(let He=0,Pe=F.length;He<Pe;He++){let Ne=F[He],ct=Ne.object,Vt=Ne.geometry,ft=Ne.material,xn=Ne.group;if(ft.side===Ut&&ct.layers.test(z.layers)){let at=ft.side;ft.side=Ht,ft.needsUpdate=!0,gl(ct,H,z,Vt,ft,xn),ft.side=at,ft.needsUpdate=!0,Re=!0}}Re===!0&&(M.updateMultisampleRenderTarget(be),M.updateRenderTargetMipmap(be)),g.setRenderTarget(Ce),g.setClearColor($,L),g.toneMapping=we}function Ir(E,F,H){let z=F.isScene===!0?F.overrideMaterial:null;for(let O=0,pe=E.length;O<pe;O++){let Ce=E[O],we=Ce.object,Re=Ce.geometry,He=z===null?Ce.material:z,Pe=Ce.group;we.layers.test(H.layers)&&gl(we,F,H,Re,He,Pe)}}function gl(E,F,H,z,O,pe){E.onBeforeRender(g,F,H,z,O,pe),E.modelViewMatrix.multiplyMatrices(H.matrixWorldInverse,E.matrixWorld),E.normalMatrix.getNormalMatrix(E.modelViewMatrix),O.onBeforeRender(g,F,H,z,E,pe),O.transparent===!0&&O.side===Ut&&O.forceSinglePass===!1?(O.side=Ht,O.needsUpdate=!0,g.renderBufferDirect(H,F,z,O,E,pe),O.side=Un,O.needsUpdate=!0,g.renderBufferDirect(H,F,z,O,E,pe),O.side=Ut):g.renderBufferDirect(H,F,z,O,E,pe),E.onAfterRender(g,F,H,z,O,pe)}function Pr(E,F,H){F.isScene!==!0&&(F=_e);let z=Ie.get(E),O=f.state.lights,pe=f.state.shadowsArray,Ce=O.state.version,we=xe.getParameters(E,O.state,pe,F,H),Re=xe.getProgramCacheKey(we),He=z.programs;z.environment=E.isMeshStandardMaterial?F.environment:null,z.fog=F.fog,z.envMap=(E.isMeshStandardMaterial?U:b).get(E.envMap||z.environment),He===void 0&&(E.addEventListener("dispose",ae),He=new Map,z.programs=He);let Pe=He.get(Re);if(Pe!==void 0){if(z.currentProgram===Pe&&z.lightsStateVersion===Ce)return bl(E,we),Pe}else we.uniforms=xe.getUniforms(E),E.onBuild(H,we,g),E.onBeforeCompile(we,g),Pe=xe.acquireProgram(we,Re),He.set(Re,Pe),z.uniforms=we.uniforms;let Ne=z.uniforms;return(!E.isShaderMaterial&&!E.isRawShaderMaterial||E.clipping===!0)&&(Ne.clippingPlanes=Fe.uniform),bl(E,we),z.needsLights=xh(E),z.lightsStateVersion=Ce,z.needsLights&&(Ne.ambientLightColor.value=O.state.ambient,Ne.lightProbe.value=O.state.probe,Ne.directionalLights.value=O.state.directional,Ne.directionalLightShadows.value=O.state.directionalShadow,Ne.spotLights.value=O.state.spot,Ne.spotLightShadows.value=O.state.spotShadow,Ne.rectAreaLights.value=O.state.rectArea,Ne.ltc_1.value=O.state.rectAreaLTC1,Ne.ltc_2.value=O.state.rectAreaLTC2,Ne.pointLights.value=O.state.point,Ne.pointLightShadows.value=O.state.pointShadow,Ne.hemisphereLights.value=O.state.hemi,Ne.directionalShadowMap.value=O.state.directionalShadowMap,Ne.directionalShadowMatrix.value=O.state.directionalShadowMatrix,Ne.spotShadowMap.value=O.state.spotShadowMap,Ne.spotLightMatrix.value=O.state.spotLightMatrix,Ne.spotLightMap.value=O.state.spotLightMap,Ne.pointShadowMap.value=O.state.pointShadowMap,Ne.pointShadowMatrix.value=O.state.pointShadowMatrix),z.currentProgram=Pe,z.uniformsList=null,Pe}function yl(E){if(E.uniformsList===null){let F=E.currentProgram.getUniforms();E.uniformsList=Hi.seqWithValue(F.seq,E.uniforms)}return E.uniformsList}function bl(E,F){let H=Ie.get(E);H.outputColorSpace=F.outputColorSpace,H.batching=F.batching,H.instancing=F.instancing,H.instancingColor=F.instancingColor,H.skinning=F.skinning,H.morphTargets=F.morphTargets,H.morphNormals=F.morphNormals,H.morphColors=F.morphColors,H.morphTargetsCount=F.morphTargetsCount,H.numClippingPlanes=F.numClippingPlanes,H.numIntersection=F.numClipIntersection,H.vertexAlphas=F.vertexAlphas,H.vertexTangents=F.vertexTangents,H.toneMapping=F.toneMapping}function mh(E,F,H,z,O){F.isScene!==!0&&(F=_e),M.resetTextureUnits();let pe=F.fog,Ce=z.isMeshStandardMaterial?F.environment:null,we=w===null?g.outputColorSpace:w.isXRRenderTarget===!0?w.texture.colorSpace:sn,Re=(z.isMeshStandardMaterial?U:b).get(z.envMap||Ce),He=z.vertexColors===!0&&!!H.attributes.color&&H.attributes.color.itemSize===4,Pe=!!H.attributes.tangent&&(!!z.normalMap||z.anisotropy>0),Ne=!!H.morphAttributes.position,ct=!!H.morphAttributes.normal,Vt=!!H.morphAttributes.color,ft=kn;z.toneMapped&&(w===null||w.isXRRenderTarget===!0)&&(ft=g.toneMapping);let xn=H.morphAttributes.position||H.morphAttributes.normal||H.morphAttributes.color,at=xn!==void 0?xn.length:0,Ve=Ie.get(z),cs=f.state.lights;if(K===!0&&(ue===!0||E!==S)){let Yt=E===S&&z.id===I;Fe.setState(z,E,Yt)}let ot=!1;z.version===Ve.__version?(Ve.needsLights&&Ve.lightsStateVersion!==cs.state.version||Ve.outputColorSpace!==we||O.isBatchedMesh&&Ve.batching===!1||!O.isBatchedMesh&&Ve.batching===!0||O.isInstancedMesh&&Ve.instancing===!1||!O.isInstancedMesh&&Ve.instancing===!0||O.isSkinnedMesh&&Ve.skinning===!1||!O.isSkinnedMesh&&Ve.skinning===!0||O.isInstancedMesh&&Ve.instancingColor===!0&&O.instanceColor===null||O.isInstancedMesh&&Ve.instancingColor===!1&&O.instanceColor!==null||Ve.envMap!==Re||z.fog===!0&&Ve.fog!==pe||Ve.numClippingPlanes!==void 0&&(Ve.numClippingPlanes!==Fe.numPlanes||Ve.numIntersection!==Fe.numIntersection)||Ve.vertexAlphas!==He||Ve.vertexTangents!==Pe||Ve.morphTargets!==Ne||Ve.morphNormals!==ct||Ve.morphColors!==Vt||Ve.toneMapping!==ft||Te.isWebGL2===!0&&Ve.morphTargetsCount!==at)&&(ot=!0):(ot=!0,Ve.__version=z.version);let Xn=Ve.currentProgram;ot===!0&&(Xn=Pr(z,F,O));let Sl=!1,er=!1,ds=!1,Ct=Xn.getUniforms(),$n=Ve.uniforms;if(fe.useProgram(Xn.program)&&(Sl=!0,er=!0,ds=!0),z.id!==I&&(I=z.id,er=!0),Sl||S!==E){Ct.setValue(k,"projectionMatrix",E.projectionMatrix),Ct.setValue(k,"viewMatrix",E.matrixWorldInverse);let Yt=Ct.map.cameraPosition;Yt!==void 0&&Yt.setValue(k,De.setFromMatrixPosition(E.matrixWorld)),Te.logarithmicDepthBuffer&&Ct.setValue(k,"logDepthBufFC",2/(Math.log(E.far+1)/Math.LN2)),(z.isMeshPhongMaterial||z.isMeshToonMaterial||z.isMeshLambertMaterial||z.isMeshBasicMaterial||z.isMeshStandardMaterial||z.isShaderMaterial)&&Ct.setValue(k,"isOrthographic",E.isOrthographicCamera===!0),S!==E&&(S=E,er=!0,ds=!0)}if(O.isSkinnedMesh){Ct.setOptional(k,O,"bindMatrix"),Ct.setOptional(k,O,"bindMatrixInverse");let Yt=O.skeleton;Yt&&(Te.floatVertexTextures?(Yt.boneTexture===null&&Yt.computeBoneTexture(),Ct.setValue(k,"boneTexture",Yt.boneTexture,M)):console.warn("THREE.WebGLRenderer: SkinnedMesh can only be used with WebGL 2. With WebGL 1 OES_texture_float and vertex textures support is required."))}O.isBatchedMesh&&(Ct.setOptional(k,O,"batchingTexture"),Ct.setValue(k,"batchingTexture",O._matricesTexture,M));let us=H.morphAttributes;if((us.position!==void 0||us.normal!==void 0||us.color!==void 0&&Te.isWebGL2===!0)&&T.update(O,H,Xn),(er||Ve.receiveShadow!==O.receiveShadow)&&(Ve.receiveShadow=O.receiveShadow,Ct.setValue(k,"receiveShadow",O.receiveShadow)),z.isMeshGouraudMaterial&&z.envMap!==null&&($n.envMap.value=Re,$n.flipEnvMap.value=Re.isCubeTexture&&Re.isRenderTargetTexture===!1?-1:1),er&&(Ct.setValue(k,"toneMappingExposure",g.toneMappingExposure),Ve.needsLights&&fh($n,ds),pe&&z.fog===!0&&de.refreshFogUniforms($n,pe),de.refreshMaterialUniforms($n,z,Y,V,be),Hi.upload(k,yl(Ve),$n,M)),z.isShaderMaterial&&z.uniformsNeedUpdate===!0&&(Hi.upload(k,yl(Ve),$n,M),z.uniformsNeedUpdate=!1),z.isSpriteMaterial&&Ct.setValue(k,"center",O.center),Ct.setValue(k,"modelViewMatrix",O.modelViewMatrix),Ct.setValue(k,"normalMatrix",O.normalMatrix),Ct.setValue(k,"modelMatrix",O.matrixWorld),z.isShaderMaterial||z.isRawShaderMaterial){let Yt=z.uniformsGroups;for(let hs=0,gh=Yt.length;hs<gh;hs++)if(Te.isWebGL2){let Cl=Yt[hs];ze.update(Cl,Xn),ze.bind(Cl,Xn)}else console.warn("THREE.WebGLRenderer: Uniform Buffer Objects can only be used with WebGL 2.")}return Xn}function fh(E,F){E.ambientLightColor.needsUpdate=F,E.lightProbe.needsUpdate=F,E.directionalLights.needsUpdate=F,E.directionalLightShadows.needsUpdate=F,E.pointLights.needsUpdate=F,E.pointLightShadows.needsUpdate=F,E.spotLights.needsUpdate=F,E.spotLightShadows.needsUpdate=F,E.rectAreaLights.needsUpdate=F,E.hemisphereLights.needsUpdate=F}function xh(E){return E.isMeshLambertMaterial||E.isMeshToonMaterial||E.isMeshPhongMaterial||E.isMeshStandardMaterial||E.isShadowMaterial||E.isShaderMaterial&&E.lights===!0}this.getActiveCubeFace=function(){return R},this.getActiveMipmapLevel=function(){return A},this.getRenderTarget=function(){return w},this.setRenderTargetTextures=function(E,F,H){Ie.get(E.texture).__webglTexture=F,Ie.get(E.depthTexture).__webglTexture=H;let z=Ie.get(E);z.__hasExternalTextures=!0,z.__hasExternalTextures&&(z.__autoAllocateDepthBuffer=H===void 0,z.__autoAllocateDepthBuffer||Ee.has("WEBGL_multisampled_render_to_texture")===!0&&(console.warn("THREE.WebGLRenderer: Render-to-texture extension was disabled because an external texture was provided"),z.__useRenderToTexture=!1))},this.setRenderTargetFramebuffer=function(E,F){let H=Ie.get(E);H.__webglFramebuffer=F,H.__useDefaultFramebuffer=F===void 0},this.setRenderTarget=function(E,F=0,H=0){w=E,R=F,A=H;let z=!0,O=null,pe=!1,Ce=!1;if(E){let Re=Ie.get(E);Re.__useDefaultFramebuffer!==void 0?(fe.bindFramebuffer(k.FRAMEBUFFER,null),z=!1):Re.__webglFramebuffer===void 0?M.setupRenderTarget(E):Re.__hasExternalTextures&&M.rebindTextures(E,Ie.get(E.texture).__webglTexture,Ie.get(E.depthTexture).__webglTexture);let He=E.texture;(He.isData3DTexture||He.isDataArrayTexture||He.isCompressedArrayTexture)&&(Ce=!0);let Pe=Ie.get(E).__webglFramebuffer;E.isWebGLCubeRenderTarget?(Array.isArray(Pe[F])?O=Pe[F][H]:O=Pe[F],pe=!0):Te.isWebGL2&&E.samples>0&&M.useMultisampledRTT(E)===!1?O=Ie.get(E).__webglMultisampledFramebuffer:Array.isArray(Pe)?O=Pe[H]:O=Pe,v.copy(E.viewport),P.copy(E.scissor),G=E.scissorTest}else v.copy(Q).multiplyScalar(Y).floor(),P.copy(ne).multiplyScalar(Y).floor(),G=he;if(fe.bindFramebuffer(k.FRAMEBUFFER,O)&&Te.drawBuffers&&z&&fe.drawBuffers(E,O),fe.viewport(v),fe.scissor(P),fe.setScissorTest(G),pe){let Re=Ie.get(E.texture);k.framebufferTexture2D(k.FRAMEBUFFER,k.COLOR_ATTACHMENT0,k.TEXTURE_CUBE_MAP_POSITIVE_X+F,Re.__webglTexture,H)}else if(Ce){let Re=Ie.get(E.texture),He=F||0;k.framebufferTextureLayer(k.FRAMEBUFFER,k.COLOR_ATTACHMENT0,Re.__webglTexture,H||0,He)}I=-1},this.readRenderTargetPixels=function(E,F,H,z,O,pe,Ce){if(!(E&&E.isWebGLRenderTarget)){console.error("THREE.WebGLRenderer.readRenderTargetPixels: renderTarget is not THREE.WebGLRenderTarget.");return}let we=Ie.get(E).__webglFramebuffer;if(E.isWebGLCubeRenderTarget&&Ce!==void 0&&(we=we[Ce]),we){fe.bindFramebuffer(k.FRAMEBUFFER,we);try{let Re=E.texture,He=Re.format,Pe=Re.type;if(He!==yt&&ie.convert(He)!==k.getParameter(k.IMPLEMENTATION_COLOR_READ_FORMAT)){console.error("THREE.WebGLRenderer.readRenderTargetPixels: renderTarget is not in RGBA or implementation defined format.");return}let Ne=Pe===ur&&(Ee.has("EXT_color_buffer_half_float")||Te.isWebGL2&&Ee.has("EXT_color_buffer_float"));if(Pe!==Jt&&ie.convert(Pe)!==k.getParameter(k.IMPLEMENTATION_COLOR_READ_TYPE)&&!(Pe===Fn&&(Te.isWebGL2||Ee.has("OES_texture_float")||Ee.has("WEBGL_color_buffer_float")))&&!Ne){console.error("THREE.WebGLRenderer.readRenderTargetPixels: renderTarget is not in UnsignedByteType or implementation defined type.");return}F>=0&&F<=E.width-z&&H>=0&&H<=E.height-O&&k.readPixels(F,H,z,O,ie.convert(He),ie.convert(Pe),pe)}finally{let Re=w!==null?Ie.get(w).__webglFramebuffer:null;fe.bindFramebuffer(k.FRAMEBUFFER,Re)}}},this.copyFramebufferToTexture=function(E,F,H=0){let z=Math.pow(2,-H),O=Math.floor(F.image.width*z),pe=Math.floor(F.image.height*z);M.setTexture2D(F,0),k.copyTexSubImage2D(k.TEXTURE_2D,H,0,0,E.x,E.y,O,pe),fe.unbindTexture()},this.copyTextureToTexture=function(E,F,H,z=0){let O=F.image.width,pe=F.image.height,Ce=ie.convert(H.format),we=ie.convert(H.type);M.setTexture2D(H,0),k.pixelStorei(k.UNPACK_FLIP_Y_WEBGL,H.flipY),k.pixelStorei(k.UNPACK_PREMULTIPLY_ALPHA_WEBGL,H.premultiplyAlpha),k.pixelStorei(k.UNPACK_ALIGNMENT,H.unpackAlignment),F.isDataTexture?k.texSubImage2D(k.TEXTURE_2D,z,E.x,E.y,O,pe,Ce,we,F.image.data):F.isCompressedTexture?k.compressedTexSubImage2D(k.TEXTURE_2D,z,E.x,E.y,F.mipmaps[0].width,F.mipmaps[0].height,Ce,F.mipmaps[0].data):k.texSubImage2D(k.TEXTURE_2D,z,E.x,E.y,Ce,we,F.image),z===0&&H.generateMipmaps&&k.generateMipmap(k.TEXTURE_2D),fe.unbindTexture()},this.copyTextureToTexture3D=function(E,F,H,z,O=0){if(g.isWebGL1Renderer){console.warn("THREE.WebGLRenderer.copyTextureToTexture3D: can only be used with WebGL2.");return}let pe=E.max.x-E.min.x+1,Ce=E.max.y-E.min.y+1,we=E.max.z-E.min.z+1,Re=ie.convert(z.format),He=ie.convert(z.type),Pe;if(z.isData3DTexture)M.setTexture3D(z,0),Pe=k.TEXTURE_3D;else if(z.isDataArrayTexture||z.isCompressedArrayTexture)M.setTexture2DArray(z,0),Pe=k.TEXTURE_2D_ARRAY;else{console.warn("THREE.WebGLRenderer.copyTextureToTexture3D: only supports THREE.DataTexture3D and THREE.DataTexture2DArray.");return}k.pixelStorei(k.UNPACK_FLIP_Y_WEBGL,z.flipY),k.pixelStorei(k.UNPACK_PREMULTIPLY_ALPHA_WEBGL,z.premultiplyAlpha),k.pixelStorei(k.UNPACK_ALIGNMENT,z.unpackAlignment);let Ne=k.getParameter(k.UNPACK_ROW_LENGTH),ct=k.getParameter(k.UNPACK_IMAGE_HEIGHT),Vt=k.getParameter(k.UNPACK_SKIP_PIXELS),ft=k.getParameter(k.UNPACK_SKIP_ROWS),xn=k.getParameter(k.UNPACK_SKIP_IMAGES),at=H.isCompressedTexture?H.mipmaps[O]:H.image;k.pixelStorei(k.UNPACK_ROW_LENGTH,at.width),k.pixelStorei(k.UNPACK_IMAGE_HEIGHT,at.height),k.pixelStorei(k.UNPACK_SKIP_PIXELS,E.min.x),k.pixelStorei(k.UNPACK_SKIP_ROWS,E.min.y),k.pixelStorei(k.UNPACK_SKIP_IMAGES,E.min.z),H.isDataTexture||H.isData3DTexture?k.texSubImage3D(Pe,O,F.x,F.y,F.z,pe,Ce,we,Re,He,at.data):H.isCompressedArrayTexture?(console.warn("THREE.WebGLRenderer.copyTextureToTexture3D: untested support for compressed srcTexture."),k.compressedTexSubImage3D(Pe,O,F.x,F.y,F.z,pe,Ce,we,Re,at.data)):k.texSubImage3D(Pe,O,F.x,F.y,F.z,pe,Ce,we,Re,He,at),k.pixelStorei(k.UNPACK_ROW_LENGTH,Ne),k.pixelStorei(k.UNPACK_IMAGE_HEIGHT,ct),k.pixelStorei(k.UNPACK_SKIP_PIXELS,Vt),k.pixelStorei(k.UNPACK_SKIP_ROWS,ft),k.pixelStorei(k.UNPACK_SKIP_IMAGES,xn),O===0&&z.generateMipmaps&&k.generateMipmap(Pe),fe.unbindTexture()},this.initTexture=function(E){E.isCubeTexture?M.setTextureCube(E,0):E.isData3DTexture?M.setTexture3D(E,0):E.isDataArrayTexture||E.isCompressedArrayTexture?M.setTexture2DArray(E,0):M.setTexture2D(E,0),fe.unbindTexture()},this.resetState=function(){R=0,A=0,w=null,fe.reset(),ye.reset()},typeof __THREE_DEVTOOLS__<"u"&&__THREE_DEVTOOLS__.dispatchEvent(new CustomEvent("observe",{detail:this}))}get coordinateSystem(){return vn}get outputColorSpace(){return this._outputColorSpace}set outputColorSpace(e){this._outputColorSpace=e;let t=this.getContext();t.drawingBufferColorSpace=e===Lo?"display-p3":"srgb",t.unpackColorSpace=je.workingColorSpace===Na?"display-p3":"srgb"}get outputEncoding(){return console.warn("THREE.WebGLRenderer: Property .outputEncoding has been removed. Use .outputColorSpace instead."),this.outputColorSpace===St?ii:sd}set outputEncoding(e){console.warn("THREE.WebGLRenderer: Property .outputEncoding has been removed. Use .outputColorSpace instead."),this.outputColorSpace=e===ii?St:sn}get useLegacyLights(){return console.warn("THREE.WebGLRenderer: The property .useLegacyLights has been deprecated. Migrate your lighting according to the following guide: https://discourse.threejs.org/t/updates-to-lighting-in-three-js-r155/53733."),this._useLegacyLights}set useLegacyLights(e){console.warn("THREE.WebGLRenderer: The property .useLegacyLights has been deprecated. Migrate your lighting according to the following guide: https://discourse.threejs.org/t/updates-to-lighting-in-three-js-r155/53733."),this._useLegacyLights=e}},ho=class extends gr{};ho.prototype.isWebGL1Renderer=!0;var _a=class extends Ft{constructor(){super(),this.isScene=!0,this.type="Scene",this.background=null,this.environment=null,this.fog=null,this.backgroundBlurriness=0,this.backgroundIntensity=1,this.overrideMaterial=null,typeof __THREE_DEVTOOLS__<"u"&&__THREE_DEVTOOLS__.dispatchEvent(new CustomEvent("observe",{detail:this}))}copy(e,t){return super.copy(e,t),e.background!==null&&(this.background=e.background.clone()),e.environment!==null&&(this.environment=e.environment.clone()),e.fog!==null&&(this.fog=e.fog.clone()),this.backgroundBlurriness=e.backgroundBlurriness,this.backgroundIntensity=e.backgroundIntensity,e.overrideMaterial!==null&&(this.overrideMaterial=e.overrideMaterial.clone()),this.matrixAutoUpdate=e.matrixAutoUpdate,this}toJSON(e){let t=super.toJSON(e);return this.fog!==null&&(t.object.fog=this.fog.toJSON()),this.backgroundBlurriness>0&&(t.object.backgroundBlurriness=this.backgroundBlurriness),this.backgroundIntensity!==1&&(t.object.backgroundIntensity=this.backgroundIntensity),t}};var wn=class extends Pt{constructor(e=null,t=1,n=1,r,a,s,o,l,c=lt,d=lt,u,h){super(null,s,o,l,c,d,r,a,u,h),this.isDataTexture=!0,this.image={data:e,width:t,height:n},this.generateMipmaps=!1,this.flipY=!1,this.unpackAlignment=1}};var Ma=class extends rt{constructor(e,t,n,r=1){super(e,t,n),this.isInstancedBufferAttribute=!0,this.meshPerAttribute=r}copy(e){return super.copy(e),this.meshPerAttribute=e.meshPerAttribute,this}toJSON(){let e=super.toJSON();return e.meshPerAttribute=this.meshPerAttribute,e.isInstancedBufferAttribute=!0,e}},Ii=new Ke,Vc=new Ke,ia=[],Wc=new _n,v0=new Ke,ar=new tt,sr=new Mn,wa=class extends tt{constructor(e,t,n){super(e,t),this.isInstancedMesh=!0,this.instanceMatrix=new Ma(new Float32Array(n*16),16),this.instanceColor=null,this.count=n,this.boundingBox=null,this.boundingSphere=null;for(let r=0;r<n;r++)this.setMatrixAt(r,v0)}computeBoundingBox(){let e=this.geometry,t=this.count;this.boundingBox===null&&(this.boundingBox=new _n),e.boundingBox===null&&e.computeBoundingBox(),this.boundingBox.makeEmpty();for(let n=0;n<t;n++)this.getMatrixAt(n,Ii),Wc.copy(e.boundingBox).applyMatrix4(Ii),this.boundingBox.union(Wc)}computeBoundingSphere(){let e=this.geometry,t=this.count;this.boundingSphere===null&&(this.boundingSphere=new Mn),e.boundingSphere===null&&e.computeBoundingSphere(),this.boundingSphere.makeEmpty();for(let n=0;n<t;n++)this.getMatrixAt(n,Ii),sr.copy(e.boundingSphere).applyMatrix4(Ii),this.boundingSphere.union(sr)}copy(e,t){return super.copy(e,t),this.instanceMatrix.copy(e.instanceMatrix),e.instanceColor!==null&&(this.instanceColor=e.instanceColor.clone()),this.count=e.count,e.boundingBox!==null&&(this.boundingBox=e.boundingBox.clone()),e.boundingSphere!==null&&(this.boundingSphere=e.boundingSphere.clone()),this}getColorAt(e,t){t.fromArray(this.instanceColor.array,e*3)}getMatrixAt(e,t){t.fromArray(this.instanceMatrix.array,e*16)}raycast(e,t){let n=this.matrixWorld,r=this.count;if(ar.geometry=this.geometry,ar.material=this.material,ar.material!==void 0&&(this.boundingSphere===null&&this.computeBoundingSphere(),sr.copy(this.boundingSphere),sr.applyMatrix4(n),e.ray.intersectsSphere(sr)!==!1))for(let a=0;a<r;a++){this.getMatrixAt(a,Ii),Vc.multiplyMatrices(n,Ii),ar.matrixWorld=Vc,ar.raycast(e,ia);for(let s=0,o=ia.length;s<o;s++){let l=ia[s];l.instanceId=a,l.object=this,t.push(l)}ia.length=0}}setColorAt(e,t){this.instanceColor===null&&(this.instanceColor=new Ma(new Float32Array(this.instanceMatrix.count*3),3)),t.toArray(this.instanceColor.array,e*3)}setMatrixAt(e,t){t.toArray(this.instanceMatrix.array,e*16)}updateMorphTargets(){}dispose(){this.dispatchEvent({type:"dispose"})}};var yr=class extends Hn{constructor(e){super(),this.isLineBasicMaterial=!0,this.type="LineBasicMaterial",this.color=new Ge(16777215),this.map=null,this.linewidth=1,this.linecap="round",this.linejoin="round",this.fog=!0,this.setValues(e)}copy(e){return super.copy(e),this.color.copy(e.color),this.map=e.map,this.linewidth=e.linewidth,this.linecap=e.linecap,this.linejoin=e.linejoin,this.fog=e.fog,this}},qc=new D,Xc=new D,$c=new Ke,zs=new ai,ra=new Mn,po=class extends Ft{constructor(e=new wt,t=new yr){super(),this.isLine=!0,this.type="Line",this.geometry=e,this.material=t,this.updateMorphTargets()}copy(e,t){return super.copy(e,t),this.material=Array.isArray(e.material)?e.material.slice():e.material,this.geometry=e.geometry,this}computeLineDistances(){let e=this.geometry;if(e.index===null){let t=e.attributes.position,n=[0];for(let r=1,a=t.count;r<a;r++)qc.fromBufferAttribute(t,r-1),Xc.fromBufferAttribute(t,r),n[r]=n[r-1],n[r]+=qc.distanceTo(Xc);e.setAttribute("lineDistance",new Xt(n,1))}else console.warn("THREE.Line.computeLineDistances(): Computation only possible with non-indexed BufferGeometry.");return this}raycast(e,t){let n=this.geometry,r=this.matrixWorld,a=e.params.Line.threshold,s=n.drawRange;if(n.boundingSphere===null&&n.computeBoundingSphere(),ra.copy(n.boundingSphere),ra.applyMatrix4(r),ra.radius+=a,e.ray.intersectsSphere(ra)===!1)return;$c.copy(r).invert(),zs.copy(e.ray).applyMatrix4($c);let o=a/((this.scale.x+this.scale.y+this.scale.z)/3),l=o*o,c=new D,d=new D,u=new D,h=new D,p=this.isLineSegments?2:1,x=n.index,f=n.attributes.position;if(x!==null){let m=Math.max(0,s.start),C=Math.min(x.count,s.start+s.count);for(let g=m,_=C-1;g<_;g+=p){let R=x.getX(g),A=x.getX(g+1);if(c.fromBufferAttribute(f,R),d.fromBufferAttribute(f,A),zs.distanceSqToSegment(c,d,h,u)>l)continue;h.applyMatrix4(this.matrixWorld);let I=e.ray.origin.distanceTo(h);I<e.near||I>e.far||t.push({distance:I,point:u.clone().applyMatrix4(this.matrixWorld),index:g,face:null,faceIndex:null,object:this})}}else{let m=Math.max(0,s.start),C=Math.min(f.count,s.start+s.count);for(let g=m,_=C-1;g<_;g+=p){if(c.fromBufferAttribute(f,g),d.fromBufferAttribute(f,g+1),zs.distanceSqToSegment(c,d,h,u)>l)continue;h.applyMatrix4(this.matrixWorld);let A=e.ray.origin.distanceTo(h);A<e.near||A>e.far||t.push({distance:A,point:u.clone().applyMatrix4(this.matrixWorld),index:g,face:null,faceIndex:null,object:this})}}}updateMorphTargets(){let t=this.geometry.morphAttributes,n=Object.keys(t);if(n.length>0){let r=t[n[0]];if(r!==void 0){this.morphTargetInfluences=[],this.morphTargetDictionary={};for(let a=0,s=r.length;a<s;a++){let o=r[a].name||String(a);this.morphTargetInfluences.push(0),this.morphTargetDictionary[o]=a}}}}};var Aa=class extends po{constructor(e,t){super(e,t),this.isLineLoop=!0,this.type="LineLoop"}};var Ta=class extends Pt{constructor(e,t,n,r,a,s,o,l,c){super(e,t,n,r,a,s,o,l,c),this.isCanvasTexture=!0,this.needsUpdate=!0}};var Ra=class i extends wt{constructor(e=1,t=1,n=1,r=32,a=1,s=!1,o=0,l=Math.PI*2){super(),this.type="CylinderGeometry",this.parameters={radiusTop:e,radiusBottom:t,height:n,radialSegments:r,heightSegments:a,openEnded:s,thetaStart:o,thetaLength:l};let c=this;r=Math.floor(r),a=Math.floor(a);let d=[],u=[],h=[],p=[],x=0,y=[],f=n/2,m=0;C(),s===!1&&(e>0&&g(!0),t>0&&g(!1)),this.setIndex(d),this.setAttribute("position",new Xt(u,3)),this.setAttribute("normal",new Xt(h,3)),this.setAttribute("uv",new Xt(p,2));function C(){let _=new D,R=new D,A=0,w=(t-e)/n;for(let I=0;I<=a;I++){let S=[],v=I/a,P=v*(t-e)+e;for(let G=0;G<=r;G++){let $=G/r,L=$*l+o,N=Math.sin(L),V=Math.cos(L);R.x=P*N,R.y=-v*n+f,R.z=P*V,u.push(R.x,R.y,R.z),_.set(N,w,V).normalize(),h.push(_.x,_.y,_.z),p.push($,1-v),S.push(x++)}y.push(S)}for(let I=0;I<r;I++)for(let S=0;S<a;S++){let v=y[S][I],P=y[S+1][I],G=y[S+1][I+1],$=y[S][I+1];d.push(v,P,$),d.push(P,G,$),A+=6}c.addGroup(m,A,0),m+=A}function g(_){let R=x,A=new Ae,w=new D,I=0,S=_===!0?e:t,v=_===!0?1:-1;for(let G=1;G<=r;G++)u.push(0,f*v,0),h.push(0,v,0),p.push(.5,.5),x++;let P=x;for(let G=0;G<=r;G++){let L=G/r*l+o,N=Math.cos(L),V=Math.sin(L);w.x=S*V,w.y=f*v,w.z=S*N,u.push(w.x,w.y,w.z),h.push(0,v,0),A.x=N*.5+.5,A.y=V*.5*v+.5,p.push(A.x,A.y),x++}for(let G=0;G<r;G++){let $=R+G,L=P+G;_===!0?d.push(L,L+1,$):d.push(L+1,L,$),I+=3}c.addGroup(m,I,_===!0?1:2),m+=I}}copy(e){return super.copy(e),this.parameters=Object.assign({},e.parameters),this}static fromJSON(e){return new i(e.radiusTop,e.radiusBottom,e.height,e.radialSegments,e.heightSegments,e.openEnded,e.thetaStart,e.thetaLength)}};var Ba=class extends Hn{constructor(e){super(),this.isMeshLambertMaterial=!0,this.type="MeshLambertMaterial",this.color=new Ge(16777215),this.map=null,this.lightMap=null,this.lightMapIntensity=1,this.aoMap=null,this.aoMapIntensity=1,this.emissive=new Ge(0),this.emissiveIntensity=1,this.emissiveMap=null,this.bumpMap=null,this.bumpScale=1,this.normalMap=null,this.normalMapType=od,this.normalScale=new Ae(1,1),this.displacementMap=null,this.displacementScale=1,this.displacementBias=0,this.specularMap=null,this.alphaMap=null,this.envMap=null,this.combine=To,this.reflectivity=1,this.refractionRatio=.98,this.wireframe=!1,this.wireframeLinewidth=1,this.wireframeLinecap="round",this.wireframeLinejoin="round",this.flatShading=!1,this.fog=!0,this.setValues(e)}copy(e){return super.copy(e),this.color.copy(e.color),this.map=e.map,this.lightMap=e.lightMap,this.lightMapIntensity=e.lightMapIntensity,this.aoMap=e.aoMap,this.aoMapIntensity=e.aoMapIntensity,this.emissive.copy(e.emissive),this.emissiveMap=e.emissiveMap,this.emissiveIntensity=e.emissiveIntensity,this.bumpMap=e.bumpMap,this.bumpScale=e.bumpScale,this.normalMap=e.normalMap,this.normalMapType=e.normalMapType,this.normalScale.copy(e.normalScale),this.displacementMap=e.displacementMap,this.displacementScale=e.displacementScale,this.displacementBias=e.displacementBias,this.specularMap=e.specularMap,this.alphaMap=e.alphaMap,this.envMap=e.envMap,this.combine=e.combine,this.reflectivity=e.reflectivity,this.refractionRatio=e.refractionRatio,this.wireframe=e.wireframe,this.wireframeLinewidth=e.wireframeLinewidth,this.wireframeLinecap=e.wireframeLinecap,this.wireframeLinejoin=e.wireframeLinejoin,this.flatShading=e.flatShading,this.fog=e.fog,this}};function aa(i,e,t){return!i||!t&&i.constructor===e?i:typeof e.BYTES_PER_ELEMENT=="number"?new e(i):Array.prototype.slice.call(i)}function _0(i){return ArrayBuffer.isView(i)&&!(i instanceof DataView)}var $i=class{constructor(e,t,n,r){this.parameterPositions=e,this._cachedIndex=0,this.resultBuffer=r!==void 0?r:new t.constructor(n),this.sampleValues=t,this.valueSize=n,this.settings=null,this.DefaultSettings_={}}evaluate(e){let t=this.parameterPositions,n=this._cachedIndex,r=t[n],a=t[n-1];n:{e:{let s;t:{i:if(!(e<r)){for(let o=n+2;;){if(r===void 0){if(e<a)break i;return n=t.length,this._cachedIndex=n,this.copySampleValue_(n-1)}if(n===o)break;if(a=r,r=t[++n],e<r)break e}s=t.length;break t}if(!(e>=a)){let o=t[1];e<o&&(n=2,a=o);for(let l=n-2;;){if(a===void 0)return this._cachedIndex=0,this.copySampleValue_(0);if(n===l)break;if(r=a,a=t[--n-1],e>=a)break e}s=n,n=0;break t}break n}for(;n<s;){let o=n+s>>>1;e<t[o]?s=o:n=o+1}if(r=t[n],a=t[n-1],a===void 0)return this._cachedIndex=0,this.copySampleValue_(0);if(r===void 0)return n=t.length,this._cachedIndex=n,this.copySampleValue_(n-1)}this._cachedIndex=n,this.intervalChanged_(n,a,r)}return this.interpolate_(n,a,e,r)}getSettings_(){return this.settings||this.DefaultSettings_}copySampleValue_(e){let t=this.resultBuffer,n=this.sampleValues,r=this.valueSize,a=e*r;for(let s=0;s!==r;++s)t[s]=n[a+s];return t}interpolate_(){throw new Error("call to abstract method")}intervalChanged_(){}},mo=class extends $i{constructor(e,t,n,r){super(e,t,n,r),this._weightPrev=-0,this._offsetPrev=-0,this._weightNext=-0,this._offsetNext=-0,this.DefaultSettings_={endingStart:Ql,endingEnd:Ql}}intervalChanged_(e,t,n){let r=this.parameterPositions,a=e-2,s=e+1,o=r[a],l=r[s];if(o===void 0)switch(this.getSettings_().endingStart){case ec:a=e,o=2*t-n;break;case tc:a=r.length-2,o=t+r[a]-r[a+1];break;default:a=e,o=n}if(l===void 0)switch(this.getSettings_().endingEnd){case ec:s=e,l=2*n-t;break;case tc:s=1,l=n+r[1]-r[0];break;default:s=e-1,l=t}let c=(n-t)*.5,d=this.valueSize;this._weightPrev=c/(t-o),this._weightNext=c/(l-n),this._offsetPrev=a*d,this._offsetNext=s*d}interpolate_(e,t,n,r){let a=this.resultBuffer,s=this.sampleValues,o=this.valueSize,l=e*o,c=l-o,d=this._offsetPrev,u=this._offsetNext,h=this._weightPrev,p=this._weightNext,x=(n-t)/(r-t),y=x*x,f=y*x,m=-h*f+2*h*y-h*x,C=(1+h)*f+(-1.5-2*h)*y+(-.5+h)*x+1,g=(-1-p)*f+(1.5+p)*y+.5*x,_=p*f-p*y;for(let R=0;R!==o;++R)a[R]=m*s[d+R]+C*s[c+R]+g*s[l+R]+_*s[u+R];return a}},fo=class extends $i{constructor(e,t,n,r){super(e,t,n,r)}interpolate_(e,t,n,r){let a=this.resultBuffer,s=this.sampleValues,o=this.valueSize,l=e*o,c=l-o,d=(n-t)/(r-t),u=1-d;for(let h=0;h!==o;++h)a[h]=s[c+h]*u+s[l+h]*d;return a}},xo=class extends $i{constructor(e,t,n,r){super(e,t,n,r)}interpolate_(e){return this.copySampleValue_(e-1)}},cn=class{constructor(e,t,n,r){if(e===void 0)throw new Error("THREE.KeyframeTrack: track name is undefined");if(t===void 0||t.length===0)throw new Error("THREE.KeyframeTrack: no keyframes in track named "+e);this.name=e,this.times=aa(t,this.TimeBufferType),this.values=aa(n,this.ValueBufferType),this.setInterpolation(r||this.DefaultInterpolation)}static toJSON(e){let t=e.constructor,n;if(t.toJSON!==this.toJSON)n=t.toJSON(e);else{n={name:e.name,times:aa(e.times,Array),values:aa(e.values,Array)};let r=e.getInterpolation();r!==e.DefaultInterpolation&&(n.interpolation=r)}return n.type=e.ValueTypeName,n}InterpolantFactoryMethodDiscrete(e){return new xo(this.times,this.values,this.getValueSize(),e)}InterpolantFactoryMethodLinear(e){return new fo(this.times,this.values,this.getValueSize(),e)}InterpolantFactoryMethodSmooth(e){return new mo(this.times,this.values,this.getValueSize(),e)}setInterpolation(e){let t;switch(e){case la:t=this.InterpolantFactoryMethodDiscrete;break;case ca:t=this.InterpolantFactoryMethodLinear;break;case bs:t=this.InterpolantFactoryMethodSmooth;break}if(t===void 0){let n="unsupported interpolation for "+this.ValueTypeName+" keyframe track named "+this.name;if(this.createInterpolant===void 0)if(e!==this.DefaultInterpolation)this.setInterpolation(this.DefaultInterpolation);else throw new Error(n);return console.warn("THREE.KeyframeTrack:",n),this}return this.createInterpolant=t,this}getInterpolation(){switch(this.createInterpolant){case this.InterpolantFactoryMethodDiscrete:return la;case this.InterpolantFactoryMethodLinear:return ca;case this.InterpolantFactoryMethodSmooth:return bs}}getValueSize(){return this.values.length/this.times.length}shift(e){if(e!==0){let t=this.times;for(let n=0,r=t.length;n!==r;++n)t[n]+=e}return this}scale(e){if(e!==1){let t=this.times;for(let n=0,r=t.length;n!==r;++n)t[n]*=e}return this}trim(e,t){let n=this.times,r=n.length,a=0,s=r-1;for(;a!==r&&n[a]<e;)++a;for(;s!==-1&&n[s]>t;)--s;if(++s,a!==0||s!==r){a>=s&&(s=Math.max(s,1),a=s-1);let o=this.getValueSize();this.times=n.slice(a,s),this.values=this.values.slice(a*o,s*o)}return this}validate(){let e=!0,t=this.getValueSize();t-Math.floor(t)!==0&&(console.error("THREE.KeyframeTrack: Invalid value size in track.",this),e=!1);let n=this.times,r=this.values,a=n.length;a===0&&(console.error("THREE.KeyframeTrack: Track is empty.",this),e=!1);let s=null;for(let o=0;o!==a;o++){let l=n[o];if(typeof l=="number"&&isNaN(l)){console.error("THREE.KeyframeTrack: Time is not a valid number.",this,o,l),e=!1;break}if(s!==null&&s>l){console.error("THREE.KeyframeTrack: Out of order keys.",this,o,l,s),e=!1;break}s=l}if(r!==void 0&&_0(r))for(let o=0,l=r.length;o!==l;++o){let c=r[o];if(isNaN(c)){console.error("THREE.KeyframeTrack: Value is not a valid number.",this,o,c),e=!1;break}}return e}optimize(){let e=this.times.slice(),t=this.values.slice(),n=this.getValueSize(),r=this.getInterpolation()===bs,a=e.length-1,s=1;for(let o=1;o<a;++o){let l=!1,c=e[o],d=e[o+1];if(c!==d&&(o!==1||c!==e[0]))if(r)l=!0;else{let u=o*n,h=u-n,p=u+n;for(let x=0;x!==n;++x){let y=t[u+x];if(y!==t[h+x]||y!==t[p+x]){l=!0;break}}}if(l){if(o!==s){e[s]=e[o];let u=o*n,h=s*n;for(let p=0;p!==n;++p)t[h+p]=t[u+p]}++s}}if(a>0){e[s]=e[a];for(let o=a*n,l=s*n,c=0;c!==n;++c)t[l+c]=t[o+c];++s}return s!==e.length?(this.times=e.slice(0,s),this.values=t.slice(0,s*n)):(this.times=e,this.values=t),this}clone(){let e=this.times.slice(),t=this.values.slice(),n=this.constructor,r=new n(this.name,e,t);return r.createInterpolant=this.createInterpolant,r}};cn.prototype.TimeBufferType=Float32Array;cn.prototype.ValueBufferType=Float32Array;cn.prototype.DefaultInterpolation=ca;var si=class extends cn{};si.prototype.ValueTypeName="bool";si.prototype.ValueBufferType=Array;si.prototype.DefaultInterpolation=la;si.prototype.InterpolantFactoryMethodLinear=void 0;si.prototype.InterpolantFactoryMethodSmooth=void 0;var go=class extends cn{};go.prototype.ValueTypeName="color";var yo=class extends cn{};yo.prototype.ValueTypeName="number";var bo=class extends $i{constructor(e,t,n,r){super(e,t,n,r)}interpolate_(e,t,n,r){let a=this.resultBuffer,s=this.sampleValues,o=this.valueSize,l=(n-t)/(r-t),c=e*o;for(let d=c+o;c!==d;c+=4)Mt.slerpFlat(a,0,s,c-o,s,c,l);return a}},br=class extends cn{InterpolantFactoryMethodLinear(e){return new bo(this.times,this.values,this.getValueSize(),e)}};br.prototype.ValueTypeName="quaternion";br.prototype.DefaultInterpolation=ca;br.prototype.InterpolantFactoryMethodSmooth=void 0;var oi=class extends cn{};oi.prototype.ValueTypeName="string";oi.prototype.ValueBufferType=Array;oi.prototype.DefaultInterpolation=la;oi.prototype.InterpolantFactoryMethodLinear=void 0;oi.prototype.InterpolantFactoryMethodSmooth=void 0;var So=class extends cn{};So.prototype.ValueTypeName="vector";var Co=class{constructor(e,t,n){let r=this,a=!1,s=0,o=0,l,c=[];this.onStart=void 0,this.onLoad=e,this.onProgress=t,this.onError=n,this.itemStart=function(d){o++,a===!1&&r.onStart!==void 0&&r.onStart(d,s,o),a=!0},this.itemEnd=function(d){s++,r.onProgress!==void 0&&r.onProgress(d,s,o),s===o&&(a=!1,r.onLoad!==void 0&&r.onLoad())},this.itemError=function(d){r.onError!==void 0&&r.onError(d)},this.resolveURL=function(d){return l?l(d):d},this.setURLModifier=function(d){return l=d,this},this.addHandler=function(d,u){return c.push(d,u),this},this.removeHandler=function(d){let u=c.indexOf(d);return u!==-1&&c.splice(u,2),this},this.getHandler=function(d){for(let u=0,h=c.length;u<h;u+=2){let p=c[u],x=c[u+1];if(p.global&&(p.lastIndex=0),p.test(d))return x}return null}}},M0=new Co,Eo=class{constructor(e){this.manager=e!==void 0?e:M0,this.crossOrigin="anonymous",this.withCredentials=!1,this.path="",this.resourcePath="",this.requestHeader={}}load(){}loadAsync(e,t){let n=this;return new Promise(function(r,a){n.load(e,r,t,a)})}parse(){}setCrossOrigin(e){return this.crossOrigin=e,this}setWithCredentials(e){return this.withCredentials=e,this}setPath(e){return this.path=e,this}setResourcePath(e){return this.resourcePath=e,this}setRequestHeader(e){return this.requestHeader=e,this}};Eo.DEFAULT_MATERIAL_NAME="__DEFAULT";var La=class extends Ft{constructor(e,t=1){super(),this.isLight=!0,this.type="Light",this.color=new Ge(e),this.intensity=t}dispose(){}copy(e,t){return super.copy(e,t),this.color.copy(e.color),this.intensity=e.intensity,this}toJSON(e){let t=super.toJSON(e);return t.object.color=this.color.getHex(),t.object.intensity=this.intensity,this.groundColor!==void 0&&(t.object.groundColor=this.groundColor.getHex()),this.distance!==void 0&&(t.object.distance=this.distance),this.angle!==void 0&&(t.object.angle=this.angle),this.decay!==void 0&&(t.object.decay=this.decay),this.penumbra!==void 0&&(t.object.penumbra=this.penumbra),this.shadow!==void 0&&(t.object.shadow=this.shadow.toJSON()),t}};var Vs=new Ke,Yc=new D,jc=new D,vo=class{constructor(e){this.camera=e,this.bias=0,this.normalBias=0,this.radius=1,this.blurSamples=8,this.mapSize=new Ae(512,512),this.map=null,this.mapPass=null,this.matrix=new Ke,this.autoUpdate=!0,this.needsUpdate=!1,this._frustum=new fr,this._frameExtents=new Ae(1,1),this._viewportCount=1,this._viewports=[new bt(0,0,1,1)]}getViewportCount(){return this._viewportCount}getFrustum(){return this._frustum}updateMatrices(e){let t=this.camera,n=this.matrix;Yc.setFromMatrixPosition(e.matrixWorld),t.position.copy(Yc),jc.setFromMatrixPosition(e.target.matrixWorld),t.lookAt(jc),t.updateMatrixWorld(),Vs.multiplyMatrices(t.projectionMatrix,t.matrixWorldInverse),this._frustum.setFromProjectionMatrix(Vs),n.set(.5,0,0,.5,0,.5,0,.5,0,0,.5,.5,0,0,0,1),n.multiply(Vs)}getViewport(e){return this._viewports[e]}getFrameExtents(){return this._frameExtents}dispose(){this.map&&this.map.dispose(),this.mapPass&&this.mapPass.dispose()}copy(e){return this.camera=e.camera.clone(),this.bias=e.bias,this.radius=e.radius,this.mapSize.copy(e.mapSize),this}clone(){return new this.constructor().copy(this)}toJSON(){let e={};return this.bias!==0&&(e.bias=this.bias),this.normalBias!==0&&(e.normalBias=this.normalBias),this.radius!==1&&(e.radius=this.radius),(this.mapSize.x!==512||this.mapSize.y!==512)&&(e.mapSize=this.mapSize.toArray()),e.camera=this.camera.toJSON(!1).object,delete e.camera.matrix,e}};var _o=class extends vo{constructor(){super(new Xi(-5,5,5,-5,.5,500)),this.isDirectionalLightShadow=!0}},Da=class extends La{constructor(e,t){super(e,t),this.isDirectionalLight=!0,this.type="DirectionalLight",this.position.copy(Ft.DEFAULT_UP),this.updateMatrix(),this.target=new Ft,this.shadow=new _o}dispose(){this.shadow.dispose()}copy(e){return super.copy(e),this.target=e.target.clone(),this.shadow=e.shadow.clone(),this}},Ia=class extends La{constructor(e,t){super(e,t),this.isAmbientLight=!0,this.type="AmbientLight"}};var Po="\\[\\]\\.:\\/",w0=new RegExp("["+Po+"]","g"),Fo="[^"+Po+"]",A0="[^"+Po.replace("\\.","")+"]",T0=/((?:WC+[\/:])*)/.source.replace("WC",Fo),R0=/(WCOD+)?/.source.replace("WCOD",A0),B0=/(?:\.(WC+)(?:\[(.+)\])?)?/.source.replace("WC",Fo),L0=/\.(WC+)(?:\[(.+)\])?/.source.replace("WC",Fo),D0=new RegExp("^"+T0+R0+B0+L0+"$"),I0=["material","materials","bones","map"],Mo=class{constructor(e,t,n){let r=n||it.parseTrackName(t);this._targetGroup=e,this._bindings=e.subscribe_(t,r)}getValue(e,t){this.bind();let n=this._targetGroup.nCachedObjects_,r=this._bindings[n];r!==void 0&&r.getValue(e,t)}setValue(e,t){let n=this._bindings;for(let r=this._targetGroup.nCachedObjects_,a=n.length;r!==a;++r)n[r].setValue(e,t)}bind(){let e=this._bindings;for(let t=this._targetGroup.nCachedObjects_,n=e.length;t!==n;++t)e[t].bind()}unbind(){let e=this._bindings;for(let t=this._targetGroup.nCachedObjects_,n=e.length;t!==n;++t)e[t].unbind()}},it=class i{constructor(e,t,n){this.path=t,this.parsedPath=n||i.parseTrackName(t),this.node=i.findNode(e,this.parsedPath.nodeName),this.rootNode=e,this.getValue=this._getValue_unbound,this.setValue=this._setValue_unbound}static create(e,t,n){return e&&e.isAnimationObjectGroup?new i.Composite(e,t,n):new i(e,t,n)}static sanitizeNodeName(e){return e.replace(/\s/g,"_").replace(w0,"")}static parseTrackName(e){let t=D0.exec(e);if(t===null)throw new Error("PropertyBinding: Cannot parse trackName: "+e);let n={nodeName:t[2],objectName:t[3],objectIndex:t[4],propertyName:t[5],propertyIndex:t[6]},r=n.nodeName&&n.nodeName.lastIndexOf(".");if(r!==void 0&&r!==-1){let a=n.nodeName.substring(r+1);I0.indexOf(a)!==-1&&(n.nodeName=n.nodeName.substring(0,r),n.objectName=a)}if(n.propertyName===null||n.propertyName.length===0)throw new Error("PropertyBinding: can not parse propertyName from trackName: "+e);return n}static findNode(e,t){if(t===void 0||t===""||t==="."||t===-1||t===e.name||t===e.uuid)return e;if(e.skeleton){let n=e.skeleton.getBoneByName(t);if(n!==void 0)return n}if(e.children){let n=function(a){for(let s=0;s<a.length;s++){let o=a[s];if(o.name===t||o.uuid===t)return o;let l=n(o.children);if(l)return l}return null},r=n(e.children);if(r)return r}return null}_getValue_unavailable(){}_setValue_unavailable(){}_getValue_direct(e,t){e[t]=this.targetObject[this.propertyName]}_getValue_array(e,t){let n=this.resolvedProperty;for(let r=0,a=n.length;r!==a;++r)e[t++]=n[r]}_getValue_arrayElement(e,t){e[t]=this.resolvedProperty[this.propertyIndex]}_getValue_toArray(e,t){this.resolvedProperty.toArray(e,t)}_setValue_direct(e,t){this.targetObject[this.propertyName]=e[t]}_setValue_direct_setNeedsUpdate(e,t){this.targetObject[this.propertyName]=e[t],this.targetObject.needsUpdate=!0}_setValue_direct_setMatrixWorldNeedsUpdate(e,t){this.targetObject[this.propertyName]=e[t],this.targetObject.matrixWorldNeedsUpdate=!0}_setValue_array(e,t){let n=this.resolvedProperty;for(let r=0,a=n.length;r!==a;++r)n[r]=e[t++]}_setValue_array_setNeedsUpdate(e,t){let n=this.resolvedProperty;for(let r=0,a=n.length;r!==a;++r)n[r]=e[t++];this.targetObject.needsUpdate=!0}_setValue_array_setMatrixWorldNeedsUpdate(e,t){let n=this.resolvedProperty;for(let r=0,a=n.length;r!==a;++r)n[r]=e[t++];this.targetObject.matrixWorldNeedsUpdate=!0}_setValue_arrayElement(e,t){this.resolvedProperty[this.propertyIndex]=e[t]}_setValue_arrayElement_setNeedsUpdate(e,t){this.resolvedProperty[this.propertyIndex]=e[t],this.targetObject.needsUpdate=!0}_setValue_arrayElement_setMatrixWorldNeedsUpdate(e,t){this.resolvedProperty[this.propertyIndex]=e[t],this.targetObject.matrixWorldNeedsUpdate=!0}_setValue_fromArray(e,t){this.resolvedProperty.fromArray(e,t)}_setValue_fromArray_setNeedsUpdate(e,t){this.resolvedProperty.fromArray(e,t),this.targetObject.needsUpdate=!0}_setValue_fromArray_setMatrixWorldNeedsUpdate(e,t){this.resolvedProperty.fromArray(e,t),this.targetObject.matrixWorldNeedsUpdate=!0}_getValue_unbound(e,t){this.bind(),this.getValue(e,t)}_setValue_unbound(e,t){this.bind(),this.setValue(e,t)}bind(){let e=this.node,t=this.parsedPath,n=t.objectName,r=t.propertyName,a=t.propertyIndex;if(e||(e=i.findNode(this.rootNode,t.nodeName),this.node=e),this.getValue=this._getValue_unavailable,this.setValue=this._setValue_unavailable,!e){console.warn("THREE.PropertyBinding: No target node found for track: "+this.path+".");return}if(n){let c=t.objectIndex;switch(n){case"materials":if(!e.material){console.error("THREE.PropertyBinding: Can not bind to material as node does not have a material.",this);return}if(!e.material.materials){console.error("THREE.PropertyBinding: Can not bind to material.materials as node.material does not have a materials array.",this);return}e=e.material.materials;break;case"bones":if(!e.skeleton){console.error("THREE.PropertyBinding: Can not bind to bones as node does not have a skeleton.",this);return}e=e.skeleton.bones;for(let d=0;d<e.length;d++)if(e[d].name===c){c=d;break}break;case"map":if("map"in e){e=e.map;break}if(!e.material){console.error("THREE.PropertyBinding: Can not bind to material as node does not have a material.",this);return}if(!e.material.map){console.error("THREE.PropertyBinding: Can not bind to material.map as node.material does not have a map.",this);return}e=e.material.map;break;default:if(e[n]===void 0){console.error("THREE.PropertyBinding: Can not bind to objectName of node undefined.",this);return}e=e[n]}if(c!==void 0){if(e[c]===void 0){console.error("THREE.PropertyBinding: Trying to bind to objectIndex of objectName, but is undefined.",this,e);return}e=e[c]}}let s=e[r];if(s===void 0){let c=t.nodeName;console.error("THREE.PropertyBinding: Trying to update property for track: "+c+"."+r+" but it wasn't found.",e);return}let o=this.Versioning.None;this.targetObject=e,e.needsUpdate!==void 0?o=this.Versioning.NeedsUpdate:e.matrixWorldNeedsUpdate!==void 0&&(o=this.Versioning.MatrixWorldNeedsUpdate);let l=this.BindingType.Direct;if(a!==void 0){if(r==="morphTargetInfluences"){if(!e.geometry){console.error("THREE.PropertyBinding: Can not bind to morphTargetInfluences because node does not have a geometry.",this);return}if(!e.geometry.morphAttributes){console.error("THREE.PropertyBinding: Can not bind to morphTargetInfluences because node does not have a geometry.morphAttributes.",this);return}e.morphTargetDictionary[a]!==void 0&&(a=e.morphTargetDictionary[a])}l=this.BindingType.ArrayElement,this.resolvedProperty=s,this.propertyIndex=a}else s.fromArray!==void 0&&s.toArray!==void 0?(l=this.BindingType.HasFromToArray,this.resolvedProperty=s):Array.isArray(s)?(l=this.BindingType.EntireArray,this.resolvedProperty=s):this.propertyName=r;this.getValue=this.GetterByBindingType[l],this.setValue=this.SetterByBindingTypeAndVersioning[l][o]}unbind(){this.node=null,this.getValue=this._getValue_unbound,this.setValue=this._setValue_unbound}};it.Composite=Mo;it.prototype.BindingType={Direct:0,EntireArray:1,ArrayElement:2,HasFromToArray:3};it.prototype.Versioning={None:0,NeedsUpdate:1,MatrixWorldNeedsUpdate:2};it.prototype.GetterByBindingType=[it.prototype._getValue_direct,it.prototype._getValue_array,it.prototype._getValue_arrayElement,it.prototype._getValue_toArray];it.prototype.SetterByBindingTypeAndVersioning=[[it.prototype._setValue_direct,it.prototype._setValue_direct_setNeedsUpdate,it.prototype._setValue_direct_setMatrixWorldNeedsUpdate],[it.prototype._setValue_array,it.prototype._setValue_array_setNeedsUpdate,it.prototype._setValue_array_setMatrixWorldNeedsUpdate],[it.prototype._setValue_arrayElement,it.prototype._setValue_arrayElement_setNeedsUpdate,it.prototype._setValue_arrayElement_setMatrixWorldNeedsUpdate],[it.prototype._setValue_fromArray,it.prototype._setValue_fromArray_setNeedsUpdate,it.prototype._setValue_fromArray_setMatrixWorldNeedsUpdate]];var uS=new Float32Array(1);var Pa=class{constructor(e,t,n=0,r=1/0){this.ray=new ai(e,t),this.near=n,this.far=r,this.camera=null,this.layers=new pr,this.params={Mesh:{},Line:{threshold:1},LOD:{},Points:{threshold:1},Sprite:{}}}set(e,t){this.ray.set(e,t)}setFromCamera(e,t){t.isPerspectiveCamera?(this.ray.origin.setFromMatrixPosition(t.matrixWorld),this.ray.direction.set(e.x,e.y,.5).unproject(t).sub(this.ray.origin).normalize(),this.camera=t):t.isOrthographicCamera?(this.ray.origin.set(e.x,e.y,(t.near+t.far)/(t.near-t.far)).unproject(t),this.ray.direction.set(0,0,-1).transformDirection(t.matrixWorld),this.camera=t):console.error("THREE.Raycaster: Unsupported camera type: "+t.type)}intersectObject(e,t=!0,n=[]){return wo(e,this,n,t),n.sort(Kc),n}intersectObjects(e,t=!0,n=[]){for(let r=0,a=e.length;r<a;r++)wo(e[r],this,n,t);return n.sort(Kc),n}};function Kc(i,e){return i.distance-e.distance}function wo(i,e,t,n){if(i.layers.test(e.layers)&&i.raycast(e,t),n===!0){let r=i.children;for(let a=0,s=r.length;a<s;a++)wo(r[a],e,t,!0)}}var Sr=class{constructor(e=1,t=0,n=0){return this.radius=e,this.phi=t,this.theta=n,this}set(e,t,n){return this.radius=e,this.phi=t,this.theta=n,this}copy(e){return this.radius=e.radius,this.phi=e.phi,this.theta=e.theta,this}makeSafe(){return this.phi=Math.max(1e-6,Math.min(Math.PI-1e-6,this.phi)),this}setFromVector3(e){return this.setFromCartesianCoords(e.x,e.y,e.z)}setFromCartesianCoords(e,t,n){return this.radius=Math.sqrt(e*e+t*t+n*n),this.radius===0?(this.theta=0,this.phi=0):(this.theta=Math.atan2(e,n),this.phi=Math.acos(_t(t/this.radius,-1,1))),this}clone(){return new this.constructor().copy(this)}};typeof __THREE_DEVTOOLS__<"u"&&__THREE_DEVTOOLS__.dispatchEvent(new CustomEvent("register",{detail:{revision:Ao}}));typeof window<"u"&&(window.__THREE__?console.warn("WARNING: Multiple instances of Three.js being imported."):window.__THREE__=Ao);var bd={type:"change"},No={type:"start"},Sd={type:"end"},Oa=new ai,Cd=new rn,P0=Math.cos(70*cd.DEG2RAD),Ha=class extends hn{constructor(e,t){super(),this.object=e,this.domElement=t,this.domElement.style.touchAction="none",this.enabled=!0,this.target=new D,this.cursor=new D,this.minDistance=0,this.maxDistance=1/0,this.minZoom=0,this.maxZoom=1/0,this.minTargetRadius=0,this.maxTargetRadius=1/0,this.minPolarAngle=0,this.maxPolarAngle=Math.PI,this.minAzimuthAngle=-1/0,this.maxAzimuthAngle=1/0,this.enableDamping=!1,this.dampingFactor=.05,this.enableZoom=!0,this.zoomSpeed=1,this.enableRotate=!0,this.rotateSpeed=1,this.enablePan=!0,this.panSpeed=1,this.screenSpacePanning=!0,this.keyPanSpeed=7,this.zoomToCursor=!1,this.autoRotate=!1,this.autoRotateSpeed=2,this.keys={LEFT:"ArrowLeft",UP:"ArrowUp",RIGHT:"ArrowRight",BOTTOM:"ArrowDown"},this.mouseButtons={LEFT:li.ROTATE,MIDDLE:li.DOLLY,RIGHT:li.PAN},this.touches={ONE:ci.ROTATE,TWO:ci.DOLLY_PAN},this.target0=this.target.clone(),this.position0=this.object.position.clone(),this.zoom0=this.object.zoom,this._domElementKeyEvents=null,this.getPolarAngle=function(){return o.phi},this.getAzimuthalAngle=function(){return o.theta},this.getDistance=function(){return this.object.position.distanceTo(this.target)},this.listenToKeyEvents=function(T){T.addEventListener("keydown",ee),this._domElementKeyEvents=T},this.stopListenToKeyEvents=function(){this._domElementKeyEvents.removeEventListener("keydown",ee),this._domElementKeyEvents=null},this.saveState=function(){n.target0.copy(n.target),n.position0.copy(n.object.position),n.zoom0=n.object.zoom},this.reset=function(){n.target.copy(n.target0),n.object.position.copy(n.position0),n.object.zoom=n.zoom0,n.object.updateProjectionMatrix(),n.dispatchEvent(bd),n.update(),a=r.NONE},this.update=function(){let T=new D,j=new Mt().setFromUnitVectors(e.up,new D(0,1,0)),oe=j.clone().invert(),ie=new D,ye=new Mt,ze=new D,Xe=2*Math.PI;return function(se=null){let B=n.object.position;T.copy(B).sub(n.target),T.applyQuaternion(j),o.setFromVector3(T),n.autoRotate&&a===r.NONE&&P(S(se)),n.enableDamping?(o.theta+=l.theta*n.dampingFactor,o.phi+=l.phi*n.dampingFactor):(o.theta+=l.theta,o.phi+=l.phi);let re=n.minAzimuthAngle,ae=n.maxAzimuthAngle;isFinite(re)&&isFinite(ae)&&(re<-Math.PI?re+=Xe:re>Math.PI&&(re-=Xe),ae<-Math.PI?ae+=Xe:ae>Math.PI&&(ae-=Xe),re<=ae?o.theta=Math.max(re,Math.min(ae,o.theta)):o.theta=o.theta>(re+ae)/2?Math.max(re,o.theta):Math.min(ae,o.theta)),o.phi=Math.max(n.minPolarAngle,Math.min(n.maxPolarAngle,o.phi)),o.makeSafe(),n.enableDamping===!0?n.target.addScaledVector(d,n.dampingFactor):n.target.add(d),n.target.sub(n.cursor),n.target.clampLength(n.minTargetRadius,n.maxTargetRadius),n.target.add(n.cursor),n.zoomToCursor&&A||n.object.isOrthographicCamera?o.radius=q(o.radius):o.radius=q(o.radius*c),T.setFromSpherical(o),T.applyQuaternion(oe),B.copy(n.target).add(T),n.object.lookAt(n.target),n.enableDamping===!0?(l.theta*=1-n.dampingFactor,l.phi*=1-n.dampingFactor,d.multiplyScalar(1-n.dampingFactor)):(l.set(0,0,0),d.set(0,0,0));let ve=!1;if(n.zoomToCursor&&A){let Se=null;if(n.object.isPerspectiveCamera){let $e=T.length();Se=q($e*c);let Ye=$e-Se;n.object.position.addScaledVector(_,Ye),n.object.updateMatrixWorld()}else if(n.object.isOrthographicCamera){let $e=new D(R.x,R.y,0);$e.unproject(n.object),n.object.zoom=Math.max(n.minZoom,Math.min(n.maxZoom,n.object.zoom/c)),n.object.updateProjectionMatrix(),ve=!0;let Ye=new D(R.x,R.y,0);Ye.unproject(n.object),n.object.position.sub(Ye).add($e),n.object.updateMatrixWorld(),Se=T.length()}else console.warn("WARNING: OrbitControls.js encountered an unknown camera type - zoom to cursor disabled."),n.zoomToCursor=!1;Se!==null&&(this.screenSpacePanning?n.target.set(0,0,-1).transformDirection(n.object.matrix).multiplyScalar(Se).add(n.object.position):(Oa.origin.copy(n.object.position),Oa.direction.set(0,0,-1).transformDirection(n.object.matrix),Math.abs(n.object.up.dot(Oa.direction))<P0?e.lookAt(n.target):(Cd.setFromNormalAndCoplanarPoint(n.object.up,n.target),Oa.intersectPlane(Cd,n.target))))}else n.object.isOrthographicCamera&&(n.object.zoom=Math.max(n.minZoom,Math.min(n.maxZoom,n.object.zoom/c)),n.object.updateProjectionMatrix(),ve=!0);return c=1,A=!1,ve||ie.distanceToSquared(n.object.position)>s||8*(1-ye.dot(n.object.quaternion))>s||ze.distanceToSquared(n.target)>0?(n.dispatchEvent(bd),ie.copy(n.object.position),ye.copy(n.object.quaternion),ze.copy(n.target),!0):!1}}(),this.dispose=function(){n.domElement.removeEventListener("contextmenu",me),n.domElement.removeEventListener("pointerdown",Ie),n.domElement.removeEventListener("pointercancel",b),n.domElement.removeEventListener("wheel",Z),n.domElement.removeEventListener("pointermove",M),n.domElement.removeEventListener("pointerup",b),n._domElementKeyEvents!==null&&(n._domElementKeyEvents.removeEventListener("keydown",ee),n._domElementKeyEvents=null)};let n=this,r={NONE:-1,ROTATE:0,DOLLY:1,PAN:2,TOUCH_ROTATE:3,TOUCH_PAN:4,TOUCH_DOLLY_PAN:5,TOUCH_DOLLY_ROTATE:6},a=r.NONE,s=1e-6,o=new Sr,l=new Sr,c=1,d=new D,u=new Ae,h=new Ae,p=new Ae,x=new Ae,y=new Ae,f=new Ae,m=new Ae,C=new Ae,g=new Ae,_=new D,R=new Ae,A=!1,w=[],I={};function S(T){return T!==null?2*Math.PI/60*n.autoRotateSpeed*T:2*Math.PI/60/60*n.autoRotateSpeed}function v(T){let j=Math.abs(T)/(100*(window.devicePixelRatio|0));return Math.pow(.95,n.zoomSpeed*j)}function P(T){l.theta-=T}function G(T){l.phi-=T}let $=function(){let T=new D;return function(oe,ie){T.setFromMatrixColumn(ie,0),T.multiplyScalar(-oe),d.add(T)}}(),L=function(){let T=new D;return function(oe,ie){n.screenSpacePanning===!0?T.setFromMatrixColumn(ie,1):(T.setFromMatrixColumn(ie,0),T.crossVectors(n.object.up,T)),T.multiplyScalar(oe),d.add(T)}}(),N=function(){let T=new D;return function(oe,ie){let ye=n.domElement;if(n.object.isPerspectiveCamera){let ze=n.object.position;T.copy(ze).sub(n.target);let Xe=T.length();Xe*=Math.tan(n.object.fov/2*Math.PI/180),$(2*oe*Xe/ye.clientHeight,n.object.matrix),L(2*ie*Xe/ye.clientHeight,n.object.matrix)}else n.object.isOrthographicCamera?($(oe*(n.object.right-n.object.left)/n.object.zoom/ye.clientWidth,n.object.matrix),L(ie*(n.object.top-n.object.bottom)/n.object.zoom/ye.clientHeight,n.object.matrix)):(console.warn("WARNING: OrbitControls.js encountered an unknown camera type - pan disabled."),n.enablePan=!1)}}();function V(T){n.object.isPerspectiveCamera||n.object.isOrthographicCamera?c/=T:(console.warn("WARNING: OrbitControls.js encountered an unknown camera type - dolly/zoom disabled."),n.enableZoom=!1)}function Y(T){n.object.isPerspectiveCamera||n.object.isOrthographicCamera?c*=T:(console.warn("WARNING: OrbitControls.js encountered an unknown camera type - dolly/zoom disabled."),n.enableZoom=!1)}function X(T,j){if(!n.zoomToCursor)return;A=!0;let oe=n.domElement.getBoundingClientRect(),ie=T-oe.left,ye=j-oe.top,ze=oe.width,Xe=oe.height;R.x=ie/ze*2-1,R.y=-(ye/Xe)*2+1,_.set(R.x,R.y,1).unproject(n.object).sub(n.object.position).normalize()}function q(T){return Math.max(n.minDistance,Math.min(n.maxDistance,T))}function Q(T){u.set(T.clientX,T.clientY)}function ne(T){X(T.clientX,T.clientX),m.set(T.clientX,T.clientY)}function he(T){x.set(T.clientX,T.clientY)}function W(T){h.set(T.clientX,T.clientY),p.subVectors(h,u).multiplyScalar(n.rotateSpeed);let j=n.domElement;P(2*Math.PI*p.x/j.clientHeight),G(2*Math.PI*p.y/j.clientHeight),u.copy(h),n.update()}function K(T){C.set(T.clientX,T.clientY),g.subVectors(C,m),g.y>0?V(v(g.y)):g.y<0&&Y(v(g.y)),m.copy(C),n.update()}function ue(T){y.set(T.clientX,T.clientY),f.subVectors(y,x).multiplyScalar(n.panSpeed),N(f.x,f.y),x.copy(y),n.update()}function be(T){X(T.clientX,T.clientY),T.deltaY<0?Y(v(T.deltaY)):T.deltaY>0&&V(v(T.deltaY)),n.update()}function ge(T){let j=!1;switch(T.code){case n.keys.UP:T.ctrlKey||T.metaKey||T.shiftKey?G(2*Math.PI*n.rotateSpeed/n.domElement.clientHeight):N(0,n.keyPanSpeed),j=!0;break;case n.keys.BOTTOM:T.ctrlKey||T.metaKey||T.shiftKey?G(-2*Math.PI*n.rotateSpeed/n.domElement.clientHeight):N(0,-n.keyPanSpeed),j=!0;break;case n.keys.LEFT:T.ctrlKey||T.metaKey||T.shiftKey?P(2*Math.PI*n.rotateSpeed/n.domElement.clientHeight):N(n.keyPanSpeed,0),j=!0;break;case n.keys.RIGHT:T.ctrlKey||T.metaKey||T.shiftKey?P(-2*Math.PI*n.rotateSpeed/n.domElement.clientHeight):N(-n.keyPanSpeed,0),j=!0;break}j&&(T.preventDefault(),n.update())}function Le(T){if(w.length===1)u.set(T.pageX,T.pageY);else{let j=qe(T),oe=.5*(T.pageX+j.x),ie=.5*(T.pageY+j.y);u.set(oe,ie)}}function De(T){if(w.length===1)x.set(T.pageX,T.pageY);else{let j=qe(T),oe=.5*(T.pageX+j.x),ie=.5*(T.pageY+j.y);x.set(oe,ie)}}function _e(T){let j=qe(T),oe=T.pageX-j.x,ie=T.pageY-j.y,ye=Math.sqrt(oe*oe+ie*ie);m.set(0,ye)}function We(T){n.enableZoom&&_e(T),n.enablePan&&De(T)}function k(T){n.enableZoom&&_e(T),n.enableRotate&&Le(T)}function pt(T){if(w.length==1)h.set(T.pageX,T.pageY);else{let oe=qe(T),ie=.5*(T.pageX+oe.x),ye=.5*(T.pageY+oe.y);h.set(ie,ye)}p.subVectors(h,u).multiplyScalar(n.rotateSpeed);let j=n.domElement;P(2*Math.PI*p.x/j.clientHeight),G(2*Math.PI*p.y/j.clientHeight),u.copy(h)}function Ee(T){if(w.length===1)y.set(T.pageX,T.pageY);else{let j=qe(T),oe=.5*(T.pageX+j.x),ie=.5*(T.pageY+j.y);y.set(oe,ie)}f.subVectors(y,x).multiplyScalar(n.panSpeed),N(f.x,f.y),x.copy(y)}function Te(T){let j=qe(T),oe=T.pageX-j.x,ie=T.pageY-j.y,ye=Math.sqrt(oe*oe+ie*ie);C.set(0,ye),g.set(0,Math.pow(C.y/m.y,n.zoomSpeed)),V(g.y),m.copy(C);let ze=(T.pageX+j.x)*.5,Xe=(T.pageY+j.y)*.5;X(ze,Xe)}function fe(T){n.enableZoom&&Te(T),n.enablePan&&Ee(T)}function Qe(T){n.enableZoom&&Te(T),n.enableRotate&&pt(T)}function Ie(T){n.enabled!==!1&&(w.length===0&&(n.domElement.setPointerCapture(T.pointerId),n.domElement.addEventListener("pointermove",M),n.domElement.addEventListener("pointerup",b)),Me(T),T.pointerType==="touch"?xe(T):U(T))}function M(T){n.enabled!==!1&&(T.pointerType==="touch"?de(T):te(T))}function b(T){Fe(T),w.length===0&&(n.domElement.releasePointerCapture(T.pointerId),n.domElement.removeEventListener("pointermove",M),n.domElement.removeEventListener("pointerup",b)),n.dispatchEvent(Sd),a=r.NONE}function U(T){let j;switch(T.button){case 0:j=n.mouseButtons.LEFT;break;case 1:j=n.mouseButtons.MIDDLE;break;case 2:j=n.mouseButtons.RIGHT;break;default:j=-1}switch(j){case li.DOLLY:if(n.enableZoom===!1)return;ne(T),a=r.DOLLY;break;case li.ROTATE:if(T.ctrlKey||T.metaKey||T.shiftKey){if(n.enablePan===!1)return;he(T),a=r.PAN}else{if(n.enableRotate===!1)return;Q(T),a=r.ROTATE}break;case li.PAN:if(T.ctrlKey||T.metaKey||T.shiftKey){if(n.enableRotate===!1)return;Q(T),a=r.ROTATE}else{if(n.enablePan===!1)return;he(T),a=r.PAN}break;default:a=r.NONE}a!==r.NONE&&n.dispatchEvent(No)}function te(T){switch(a){case r.ROTATE:if(n.enableRotate===!1)return;W(T);break;case r.DOLLY:if(n.enableZoom===!1)return;K(T);break;case r.PAN:if(n.enablePan===!1)return;ue(T);break}}function Z(T){n.enabled===!1||n.enableZoom===!1||a!==r.NONE||(T.preventDefault(),n.dispatchEvent(No),be(T),n.dispatchEvent(Sd))}function ee(T){n.enabled===!1||n.enablePan===!1||ge(T)}function xe(T){switch(J(T),w.length){case 1:switch(n.touches.ONE){case ci.ROTATE:if(n.enableRotate===!1)return;Le(T),a=r.TOUCH_ROTATE;break;case ci.PAN:if(n.enablePan===!1)return;De(T),a=r.TOUCH_PAN;break;default:a=r.NONE}break;case 2:switch(n.touches.TWO){case ci.DOLLY_PAN:if(n.enableZoom===!1&&n.enablePan===!1)return;We(T),a=r.TOUCH_DOLLY_PAN;break;case ci.DOLLY_ROTATE:if(n.enableZoom===!1&&n.enableRotate===!1)return;k(T),a=r.TOUCH_DOLLY_ROTATE;break;default:a=r.NONE}break;default:a=r.NONE}a!==r.NONE&&n.dispatchEvent(No)}function de(T){switch(J(T),a){case r.TOUCH_ROTATE:if(n.enableRotate===!1)return;pt(T),n.update();break;case r.TOUCH_PAN:if(n.enablePan===!1)return;Ee(T),n.update();break;case r.TOUCH_DOLLY_PAN:if(n.enableZoom===!1&&n.enablePan===!1)return;fe(T),n.update();break;case r.TOUCH_DOLLY_ROTATE:if(n.enableZoom===!1&&n.enableRotate===!1)return;Qe(T),n.update();break;default:a=r.NONE}}function me(T){n.enabled!==!1&&T.preventDefault()}function Me(T){w.push(T.pointerId)}function Fe(T){delete I[T.pointerId];for(let j=0;j<w.length;j++)if(w[j]==T.pointerId){w.splice(j,1);return}}function J(T){let j=I[T.pointerId];j===void 0&&(j=new Ae,I[T.pointerId]=j),j.set(T.pageX,T.pageY)}function qe(T){let j=T.pointerId===w[0]?w[1]:w[0];return I[j]}n.domElement.addEventListener("contextmenu",me),n.domElement.addEventListener("pointerdown",Ie),n.domElement.addEventListener("pointercancel",b),n.domElement.addEventListener("wheel",Z,{passive:!1}),this.update()}};var F0=new Uint8Array([119,101,98,122,101,110,35,64,33,48,49,119,101,98,122,101,110,35,64,33,48,49,119,101,98,122,101,110,35,64,33,48]),st=(i,e)=>{let t=e&31;return t===0?i>>>0:(i<<t|i>>>32-t)>>>0},zn=(i,e)=>{let t=e&31;return t===0?i>>>0:(i>>>t|i<<32-t)>>>0},nt=(i,e)=>(i[e]|i[e+1]<<8|i[e+2]<<16|i[e+3]<<24)>>>0,kt=(i,e,t)=>{i[e]=t&255,i[e+1]=t>>>8&255,i[e+2]=t>>>16&255,i[e+3]=t>>>24&255},Nt=(i,e)=>(i[e]<<24|i[e+1]<<16|i[e+2]<<8|i[e+3])>>>0,Wa=(i,e,t)=>{i[e]=t>>>24&255,i[e+1]=t>>>16&255,i[e+2]=t>>>8&255,i[e+3]=t&255};function N0(i){let e=Nt(i,0),t=Nt(i,4),n=Nt(i,8),r=Nt(i,12);return{blockSize:8,decryptBlock(a,s){let o=Nt(a,s),l=Nt(a,s+4),c=3337565984,d=2654435769;for(let u=0;u<32;u++)l=l-(((o<<4)+n^o+c^(o>>>5)+r)>>>0)>>>0,o=o-(((l<<4)+e^l+c^(l>>>5)+t)>>>0)>>>0,c=c-d>>>0;Wa(a,s,o),Wa(a,s+4,l)}}}function ko(i){return i=(i&2863311530)>>>1|(i&1431655765)<<1,i=(i&3435973836)>>>2|(i&858993459)<<2,((i&4042322160)>>>4|(i&252645135)<<4)>>>0}function Uo(i){return((i&255)<<24|(i&65280)<<8|i>>>8&65280|i>>>24)>>>0}function Oo(i){i[1]=ko(i[1]);let e=ko(i[0]);i[0]=ko(i[2]),i[2]=e}function Ho(i){let e=i[0],t=i[1],n=i[2],r=(e^t^n)>>>0;r=(st(r,16)^st(r,8))>>>0;let a=(e<<24^n>>>8^t<<8^e>>>24)>>>0,s=(t<<24^e>>>8^n<<8^t>>>24)>>>0;e=(e^r^a)>>>0,t=(t^r^s)>>>0,n=(n^r^a>>>16^s<<16)>>>0,i[0]=e,i[1]=t,i[2]=n}function k0(i){let e=st(i[2],1),t=st(i[0],22);i[0]=st(t^(i[1]|~e),1),i[2]=st(e^(t|~i[1]),22),i[1]=(i[1]^(e|~t))>>>0}function U0(i){let e=new Uint32Array([Nt(i,0),Nt(i,4),Nt(i,8)]);Ho(e),Oo(e),e[0]=Uo(e[0]),e[1]=Uo(e[1]),e[2]=Uo(e[2]);let t=new Uint32Array(3);return{blockSize:12,decryptBlock(n,r){t[0]=nt(n,r),t[1]=nt(n,r+4),t[2]=nt(n,r+8),Oo(t);let a=45489;for(let s=0;s<11;s++)t[0]=(t[0]^e[0]^a<<16)>>>0,t[1]=(t[1]^e[1])>>>0,t[2]=(t[2]^e[2]^a)>>>0,Ho(t),k0(t),a<<=1,a&65536&&(a^=69649);t[0]=(t[0]^e[0]^a<<16)>>>0,t[1]=(t[1]^e[1])>>>0,t[2]=(t[2]^e[2]^a)>>>0,Ho(t),Oo(t),kt(n,r,t[0]),kt(n,r+4,t[1]),kt(n,r+8,t[2])}}}var O0=new Uint32Array([821772500,2678128395,1810681135,1059425402,505495343,2617265619,1610868032,3483355465,3218386727,2294005173,3791863952,2563806837,1852023008,365126098,3269944861,584384398,677919599,3229601881,4280515016,2002735330,1136869587,3744433750,2289869850,2731719981,2714362070,879511577,1639411079,575934255,717107937,2857637483,576097850,2731753936,1725645e3,2810460463,5111599,767152862,2543075244,1251459544,1383482551,3052681127,3089939183,3612463449,1878520045,1510570527,2189125840,2431448366,582008916,3163445557,1265446783,1354458274,3529918736,3202711853,3073581712,3912963487,3029263377,1275016285,4249207360,2905708351,3304509486,1442611557,3585198765,2712415662,2731849581,3248163920,2283946226,208555832,2766454743,1331405426,1447828783,3315356441,3108627284,2957404670,2981538698,3339933917,1669711173,286233437,1465092821,1782121619,3862771680,710211251,980974943,1651941557,430374111,2051154026,704238805,4128970897,3144820574,2857402727,948965521,3333752299,2227686284,718756367,2269778983,2731643755,718440111,2857816721,3616097120,1113355533,2478022182,410092745,1811985197,1944238868,2696854588,1415722873,1682284203,1060277122,1998114690,1503841958,82706478,2315155686,1068173648,845149890,2167947013,1768146376,1993038550,3566826697,3390574031,940016341,3355073782,2328040721,904371731,1205506512,4094660742,2816623006,825647681,85914773,2857843460,1249926541,1417871568,3287612,3211054559,3126306446,1975924523,1353700161,2814456437,2438597621,1800716203,722146342,2873936343,1151126914,4160483941,2877670899,458611604,2866078500,3483680063,770352098,2652916994,3367839148,3940505011,3585973912,3809620402,718646636,2504206814,2914927912,3631288169,2857486607,2860018678,575749918,2857478043,718488780,2069512688,3548183469,453416197,1106044049,3032691430,52586708,3378514636,3459808877,3211506028,1785789304,218356169,3571399134,3759170522,1194783844,1523787992,3007827094,1975193539,2555452411,1341901877,3045838698,3776907964,3217423946,2802510864,2889438986,1057244207,1636348243,3761863214,1462225785,2632663439,481089165,718503062,24497053,3332243209,3344655856,3655024856,3960371065,1195698900,2971415156,3710176158,2115785917,4027663609,3525578417,2524296189,2745972565,3564906415,1372086093,1452307862,2780501478,1476592880,3389271281,18495466,2378148571,901398090,891748256,3279637769,3157290713,2560960102,1447622437,4284372637,216884176,2086908623,1879786977,3588903153,2242455666,2938092967,3559082096,2810645491,758861177,1121993112,215018983,642190776,4169236812,1196255959,2081185372,3508738393,941322904,4124243163,2877523539,1848581667,2205260958,3180453958,2589345134,3694731276,550028657,2519456284,3789985535,2973870856,2093648313,443148163,46942275,2734146937,1117713533,1115362972,1523183689,3717140224,1551984063,522195092,4010518363,1776537470,960447360,4267822970,4005896314,1435016340,1929119313,2913464185,1310552629,3579470798,3724818106,2579771631,1594623892,417127293,2715217907,2696228731,1508390405,3994398868,3925858569,3695444102,4019471449,3129199795,3770928635,3520741761,990456497,4187484609,2783367035,21106139,3840405339,631373633,3783325702,532942976,396095098,3548038825,4267192484,2564721535,2011709262,2039648873,620404603,3776170075,2898526339,3612357925,4159332703,1645490516,223693667,1567101217,3362177881,1029951347,3470931136,3570957959,1550265121,119497089,972513919,907948164,3840628539,1613718692,3594177948,465323573,2659255085,654439692,2575596212,2699288441,3127702412,277098644,624404830,4100943870,2717858591,546110314,2403699828,3655377447,1321679412,4236791657,1045293279,4010672264,895050893,2319792268,494945126,1914543101,2777056443,3894764339,2219737618,311263384,4275257268,3458730721,669096869,3584475730,3835122877,3319158237,3949359204,2005142349,2713102337,2228954793,3769984788,569394103,3855636576,1425027204,108000370,2736431443,3671869269,3043122623,1750473702,2211081108,762237499,3972989403,2798899386,3061857628,2943854345,867476300,964413654,1591880597,1594774276,2179821409,552026980,3026064248,3726140315,2283577634,3110545105,2152310760,582474363,1582640421,1383256631,2043843868,3322775884,1217180674,463797851,2763038571,480777679,2718707717,2289164131,3118346187,214354409,200212307,3810608407,3025414197,2674075964,3997296425,1847405948,1342460550,510035443,4080271814,815934613,833030224,1620250387,1945732119,2703661145,3966000196,1388869545,3456054182,2687178561,2092620194,562037615,1356438536,3409922145,3261847397,1688467115,2150901366,631725691,3840332284,549916902,3455104640,394546491,837744717,2114462948,751520235,2221554606,2415360136,3999097078,2063029875,803036379,2702586305,821456707,3019566164,360699898,4018502092,3511869016,3677355358,2402471449,812317050,49299192,2570164949,3259169295,2816732080,3331213574,3101303564,2156015656,3705598920,3546263921,143268808,3200304480,1638124008,3165189453,3341807610,578956953,2193977524,3638120073,2333881532,807278310,658237817,2969561766,1641658566,11683945,3086995007,148645947,1138423386,4158756760,1981396783,2401016740,3699783584,380097457,2680394679,2803068651,3334260286,441530178,4016580796,1375954390,761952171,891809099,2183123478,157052462,3683840763,1592404427,341349109,2438483839,1417898363,644327628,2233032776,2353769706,2201510100,220455161,1815641738,182899273,2995019788,3627381533,3702638151,2890684138,1052606899,588164016,1681439879,4038439418,2405343923,4229449282,167996282,1336969661,1688053129,2739224926,1543734051,1046297529,1138201970,2121126012,115334942,1819067631,1902159161,1941945968,2206692869,1159982321,2381300288,637164959,3952098751,3893414151,1197506559,916448331,2350892612,2932787856,3199334847,4009478890,3905886544,1373570990,2450425862,4037870920,3778841987,2456817877,286293407,124026297,3001279700,1028597854,3115296800,4208886496,2691114635,2188540206,1430237888,1218109995,3572471700,308166588,570424558,2187009021,2455094765,307733056,1310360322,3135275007,1384269543,2388071438,863238079,2359263624,2801553128,3380786597,2831162807,1470087780,1728663345,4072488799,1090516929,532123132,2389430977,1132193179,2578464191,3051079243,1670234342,1434557849,2711078940,1241591150,3314043432,3435360113,3091448339,1812415473,2198440252,267246943,796911696,3619716990,38830015,1526438404,2806502096,374413614,2943401790,1489179520,1603809326,1920779204,168801282,260042626,2358705581,1563175598,2397674057,1356499128,2217211040,514611088,2037363785,2186468373,4022173083,2792511869,2913485016,1173701892,4200428547,3896427269,1334932762,2455136706,602925377,2835607854,1613172210,41346230,2499634548,2457437618,2188827595,41386358,4172255629,1313404830,2405527007,3801973774,2217704835,873260488,2528884354,2478092616,4012915883,2555359016,2006953883,2463913485,575479328,2218240648,2099895446,660001756,2341502190,3038761536,3888151779,3848713377,3286851934,1022894237,1620365795,3449594689,1551255054,15374395,3570825345,4249311020,4151111129,3181912732,310226346,1133119310,530038928,136043402,2476768958,3107506709,2544909567,1036173560,2367337196,1681395281,1758231547,3641649032,306774401,1575354324,3716085866,1990386196,3114533736,2455606671,1262092282,3124342505,2768229131,4210529083,1833535011,423410938,660763973,2187129978,1639812e3,3508421329,3467445492,310289298,272797111,2188552562,2456863912,310240523,677093832,1013118031,901835429,3892695601,1116285435,3036471170,1337354835,243122523,520626091,277223598,4244441197,4194248841,1766575121,594173102,316590669,742362309,3536858622,4176435350,3838792410,2501204839,1229605004,3115755532,1552908988,2312334149,979407927,3959474601,1148277331,176638793,3614686272,2083809052,40992502,1340822838,2731552767,3535757508,3560899520,1354035053,122129617,7215240,2732932949,3118912700,2718203926,2539075635,3609230695,3725561661,1928887091,2882293555,1988674909,2063640240,2491088897,1459647954,4189817080,2302804382,1113892351,2237858528,1927010603,4002880361,1856122846,1594404395,2944033133,3855189863,3474975698,1643104450,4054590833,3431086530,1730235576,2984608721,3084664418,2131803598,4178205752,267404349,1617849798,1616132681,1462223176,736725533,2327058232,551665188,2945899023,1749386277,2575514597,1611482493,674206544,2201269090,3642560800,728599968,1680547377,2620414464,1388111496,453204106,4156223445,1094905244,2754698257,2201108165,3757000246,2704524545,3922940700,3996465027,2645754912,532081118,2814278639,3530793624,1246723035,1689095255,2236679235,4194438865,2116582143,3859789411,157234593,2045505824,4245003587,1687664561,4083425123,605965023,672431967,1336064205,3376611392,214114848,4258466608,3232053071,489488601,605322005,3998028058,264917351,1912574028,756637694,436560991,202637054,135989450,85393697,2152923392,3896401662,2895836408,2145855233,3535335007,115294817,3147733898,1922296357,3464822751,4117858305,1037454084,2725193275,2127856640,1417604070,1148013728,1827919605,642362335,2929772533,909348033,1346338451,3547799649,297154785,1917849091,4161712827,2883604526,3968694238,1469521537,3780077382,3375584256,1763717519,136166297,4290970789,1295325189,2134727907,2798151366,1566297257,3672928234,2677174161,2672173615,965822077,2780786062,289653839,1133871874,3491843819,35685304,1068898316,418943774,672553190,642281022,2346158704,1954014401,3037126780,4079815205,2030668546,3840588673,672283427,1776201016,359975446,3750173538,555499703,2769985273,1324923,69110472,152125443,3176785106,3822147285,1340634837,798073664,1434183902,15393959,216384236,1303690150,3881221631,3711134124,3960975413,106373927,2578434224,1455997841,1801814300,1578393881,1854262133,3188178946,3258078583,2302670060,1539295533,3505142565,3078625975,2372746020,549938159,3278284284,2620926080,181285381,2865321098,3970029511,68876850,488006234,1728155692,2608167508,836007927,2435231793,919367643,3339422534,3655756360,1457871481,40520939,1380155135,797931188,234455205,2255801827,3990488299,397000196,739833055,3077865373,2871719860,4022553888,772369276,390177364,3853951029,557662966,740064294,1640166671,1699928825,3535942136,622006121,3625353122,68743880,1742502,219489963,1664179233,1577743084,1236991741,410585305,2366487942,823226535,1050371084,3426619607,3586839478,212779912,4147118561,1819446015,1911218849,530248558,3486241071,3252585495,2886188651,3410272728,2342195030,20547779,2982490058,3032363469,3631753222,312714466,1870521650,1493008054,3491686656,615382978,4103671749,2534517445,1932181,2196105170,278426614,6369430,3274544417,2913018367,697336853,2143000447,2946413531,701099306,1558357093,2805003052,3500818408,2321334417,3567135975,216290473,3591032198,23009561,1996984579,3735042806,2024298078,3739440863,569400510,2339758983,3016033873,3097871343,3639523026,3844324983,3256173865,795471839,2951117563,4101031090,4091603803,3603732598,971261452,534414648,428311343,3389027175,2844869880,694888862,1227866773,2456207019,3043454569,2614353370,3749578031,3676663836,459166190,4132644070,1794958188,51825668,2252611902,3084671440,2036672799,3436641603,1099053433,2469121526,3059204941,1323291266,2061838604,1018778475,2233344254,2553501054,334295216,3556750194,1065731521,183467730,2127105028,745436345,2601412319,2788391185,3093987327,500390133,1155374404,389092991,150729210,3891597772,3523549952,1935325696,716645080,946045387,2901812282,1774124410,3869435775,4039581901,3293136918,3438657920,948246080,363898952,3867875531,1286266623,1598556673,68334250,630723836,1104211938,1312863373,613332731,2377784574,1101634306,441780740,3129959883,1917973735,2510624549,3238456535,2544211978,3308894634,1299840618,4076074851,1756332096,3977027158,297047435,3790297736,2265573040,3621810518,1311375015,1667687725,47300608,3299642885,2474112369,201668394,1468347890,576830978,3594690761,3742605952,1958042578,1747032512,3558991340,1408974056,3366841779,682131401,1033214337,1545599232,4265137049,206503691,103024618,2855227313,1337551222,2428998917,2963842932,4015366655,3852247746,2796956967,3865723491,3747938335,247794022,3755824572,702416469,2434691994,397379957,851939612,2314769512,218229120,1380406772,62274761,214451378,3170103466,2276210409,3845813286,28563499,446592073,1693330814,3453727194,29968656,3093872512,220656637,2470637031,77972100,1667708854,1358280214,4064765667,2395616961,325977563,4277240721,4220025399,3605526484,3355147721,811859167,3069544926,3962126810,652502677,3075892249,4132761541,3498924215,1217549313,3250244479,3858715919,3053989961,1538642152,2279026266,2875879137,574252750,3324769229,2651358713,1758150215,141295887,2719868960,3515574750,4093007735,4194485238,1082055363,3417560400,395511885,2966884026,179534037,3646028556,3738688086,1092926436,2496269142,257381841,3772900718,1636087230,1477059743,2499234752,3811018894,2675660129,3285975680,90732309,1684827095,1150307763,1723134115,3237045386,1769919919,1240018934,815675215,750138730,2239792499,1234303040,1995484674,138143821,675421338,1145607174,1936608440,3238603024,2345230278,2105974004,323969391,779555213,3004902369,2861610098,1017501463,2098600890,2628620304,2940611490,2682542546,1171473753,3656571411,3687208071,4091869518,393037935,159126506,1662887367,1147106178,391545844,3452332695,1891500680,3016609650,1851642611,546529401,1167818917,3194020571,2848076033,3953471836,575554290,475796850,4134673196,450035699,2351251534,844027695,1080539133,86184846,1554234488,3692025454,1972511363,2018339607,1491841390,1141460869,1061690759,4244549243,2008416118,2351104703,2868147542,1598468138,722020353,1027143159,212344630,1387219594,1725294528,3745187956,2500153616,458938280,4129215917,1828119673,544571780,3503225445,2297937496,1241802790,267843827,2694610800,1397140384,1558801448,3782667683,1806446719,929573330,2234912681,400817706,616011623,4121520928,3603768725,1761550015,1968522284,4053731006,4192232858,4005120285,872482584,3140537016,3894607381,2287405443,1963876937,3663887957,1584857e3,2975024454,1833426440,4025083860,4143615901,749497569,1285769319,3795025788,2514159847,23610292,3974978748,844452780,3214870880,3751928557,2213566365,1676510905,448177848,3730751033,4086298418,2307502392,871450977,3222878141,4110862042,3831651966,2735270553,1310974780,2043402188,1218528103,2736035353,4274605013,2702448458,3936360550,2693061421,162023535,2827510090,687910808,23484817,3784910947,3371371616,779677500,3503626546,3473927188,4157212626,3500679282,4248902014,2466621104,3899384794,1958663117,925738300,1283408968,3669349440,1840910019,137959847,2679828185,1239142320,1315376211,1547541505,1690155329,739140458,3128809933,3933172616,3876308834,905091803,1548541325,4040461708,3095483362,144808038,451078856,676114313,2861728291,2469707347,993665471,373509091,2599041286,4025009006,4170239449,2149739950,3275793571,3749616649,2794760199,1534877388,572371878,2590613551,1753320020,3467782511,1405125690,4270405205,633333386,3026356924,3475123903,632057672,2846462855,1404951397,3882875879,3915906424,195638627,2385783745,3902872553,1233155085,3355999740,2380578713,2702246304,2144565621,3663341248,3894384975,2502479241,4248018925,3094885567,1594115437,572884632,3385116731,767645374,1331858858,1475698373,3793881790,3532746431,1321687957,619889600,1121017241,3440213920,2070816767,2833025776,1933951238,4095615791,890643334,3874130214,859025556,360630002,925594799,1764062180,3920222280,4078305929,979562269,2810700344,4087740022,1949714515,546639971,1165388173,3069891591,1495988560,922170659,1291546247,2107952832,1813327274,3406010024,3306028637,4241950635,153207855,2313154747,1608695416,1150242611,1967526857,721801357,1220138373,3691287617,3356069787,2112743302,3281662835,1111556101,1778980689,250857638,2298507990,673216130,2846488510,3207751581,3562756981,3008625920,3417367384,2198807050,529510932,3547516680,3426503187,2364944742,102533054,2294910856,1617093527,1204784762,3066581635,1019391227,1069574518,1317995090,1691889997,3661132003,510022745,3238594800,1362108837,1817929911,2184153760,805817662,1953603311,3699844737,120799444,2118332377,207536705,2282301548,4120041617,145305846,2508124933,3086745533,3261524335,1877257368,2977164480,3160454186,2503252186,4221677074,759945014,254147243,2767453419,3801518371,629083197,2471014217,907280572,3900796746,940896768,2751021123,2625262786,3161476951,3661752313,3260732218,1425318020,2977912069,1496677566,3988592072,2140652971,3126511541,3069632175,977771578,1392695845,1698528874,1411812681,1369733098,1343739227,3620887944,1142123638,67414216,3102056737,3088749194,1626167401,2546293654,3941374235,697522451,33404913,143560186,2595682037,994885535,1247667115,3859094837,2699155541,3547024625,4114935275,2968073508,3199963069,2732024527,1237921620,951448369,1898488916,1211705605,2790989240,2233243581,3598044975,2246066201,858518887,1714274303,3485882003,713916271,2879113490,3730835617,539548191,36158695,1298409750,419087104,1358007170,749914897,2989680476,1261868530,2995193822,2690628854,3443622377,3780124940,3796824509,2976433025,4259637129,1551479e3,512490819,1296650241,951993153,2436689437,2460458047,144139966,3136204276,310820559,3068840729,643875328,1969602020,1680088954,2185813161,3283332454,672358534,198762408,896343282,276269502,3014846926,84060815,197145886,376173866,3943890818,3813173521,3545068822,1316698879,1598252827,2633424951,1233235075,859989710,2358460855,3503838400,3409603720,1203513385,1193654839,2792018475,2060853022,207403770,1144516871,3068631394,1121114134,177607304,3785736302,326409831,1929119770,2983279095,4183308101,3474579288,3200513878,3228482096,119610148,1170376745,3378393471,3163473169,951863017,3337026068,3135789130,2907618374,1183797387,2015970143,4045674555,2182986399,2952138740,3928772205,384012900,2454997643,10178499,2879818989,2596892536,111523738,2995089006,451689641,3196290696,235406569,1441906262,3890558523,3013735005,4158569349,1644036924,376726067,1006849064,3664579700,2041234796,1021632941,1374734338,2566452058,371631263,4007144233,490221539,206551450,3140638584,1053219195,1853335209,3412429660,3562156231,735133835,1623211703,3104214392,2738312436,4096837757,3366392578,3110964274,3956598718,3196820781,2038037254,3877786376,2339753847,300912036,3766732888,2372630639,1516443558,4200396704,1574567987,4069441456,4122592016,2699739776,146372218,2748961456,2043888151,35287437,2596680554,655490400,1132482787,110692520,1031794116,2188192751,1324057718,1217253157,919197030,686247489,3261139658,1028237775,3135486431,3059715558,2460921700,986174950,2661811465,4062904701,2752986992,3709736643,367056889,1353824391,731860949,1650113154,1778481506,784341916,357075625,3608602432,1074092588,2480052770,3811426202,92751289,877911070,3600361838,1231880047,480201094,3756190983,3094495953,434011822,87971354,363687820,1717726236,1901380172,3926403882,2481662265,400339184,1490350766,2661455099,1389319756,2558787174,784598401,1983468483,30828846,3550527752,2716276238,3841122214,1765724805,1955612312,1277890269,1333098070,1564029816,2704417615,1026694237,3287671188,1260819201,3349086767,1016692350,1582273796,1073413053,1995943182,694588404,1025494639,3323872702,3551898420,4146854327,453260480,1316140391,1435673405,3038941953,3486689407,1622062951,403978347,817677117,950059133,4246079218,3278066075,1486738320,1417279718,481875527,2549965225,3933690356,760697757,1452955855,3897451437,1177426808,1702951038,4085348628,2447005172,1084371187,3516436277,3068336338,1073369276,1027665953,3284188590,1230553676,1368340146,2226246512,267243139,2274220762,4070734279,2497715176,2423353163,2504755875,3793104909,3151888380,2817252029,895778965,2005530807,3871412763,237245952,86829237,296341424,3851759377,3974600970,2475086196,709006108,1994621201,2972577594,937287164,3734691505,168608556,3189338153,2225080640,3139713551,3033610191,3025041904,77524477,185966941,1208824168,2344345178,1721625922,3354191921,1066374631,1927223579,1971335949,2483503697,1551748602,2881383779,2856329572,3003241482,48746954,1398218158,2050065058,313056748,4255789917,393167848,1912293076,940740642,3465845460,3091687853,2522601570,2197016661,1727764327,364383054,492521376,1291706479,3264136376,1474851438,1685747964,2575719748,1619776915,1814040067,970743798,1561002147,2925768690,2123093554,1880132620,3151188041,697884420,2550985770,2607674513,2659114323,110200136,1489731079,997519150,1378877361,3527870668,478029773,2766872923,1022481122,431258168,1112503832,897933369,2635587303,669726182,3383752315,918222264,163866573,3246985393,3776823163,114105080,1903216136,761148244,3571337562,1690750982,3166750252,1037045171,1888456500,2010454850,642736655,616092351,365016990,1185228132,4174898510,1043824992,2023083429,2241598885,3863320456,3279669087,3674716684,108438443,2132974366,830746235,606445527,4173263986,2204105912,1844756978,2532684181,4245352700,2969441100,3796921661,1335562986,4061524517,2720232303,2679424040,634407289,885462008,3294724487,3933892248,2094100220,339117932,4048830727,3202280980,1458155303,2689246273,1022871705,2464987878,3714515309,353796843,2822958815,4256850100,4052777845,551748367,618185374,3778635579,4020649912,1904685140,3069366075,2670879810,3407193292,2954511620,4058283405,2219449317,3135758300,1120655984,3447565834,1474845562,3577699062,550456716,3466908712,2043752612,881257467,869518812,2005220179,938474677,3305539448,3850417126,1315485940,3318264702,226533026,965733244,321539988,1136104718,804158748,573969341,3708209826,937399083,3290727049,2901666755,1461057207,4013193437,4066861423,3242773476,2421326174,1581322155,3028952165,786071460,3900391652,3918438532,1485433313,4023619836,3708277595,3678951060,953673138,1467089153,1930354364,1533292819,2492563023,1346121658,1685000834,1965281866,3765933717,4190206607,2052792609,3515332758,690371149,3125873887,2180283551,2903598061,3933952357,436236910,289419410,14314871,1242357089,2904507907,1616633776,2666382180,585885352,3471299210,2699507360,1432659641,277164553,3354103607,770115018,2303809295,3741942315,3177781868,2853364978,2269453327,3774259834,987383833,1290892879,225909803,1741533526,890078084,1496906255,1111072499,916028167,243534141,1252605537,2204162171,531204876,290011180,3916834213,102027703,237315147,209093447,1486785922,220223953,2758195998,4175039106,82940208,3127791296,2569425252,518464269,1353887104,3941492737,2377294467,3935040926]);function H0(i){let e=new Uint32Array(32),t=new Uint32Array([Nt(i,0),Nt(i,4),Nt(i,8),Nt(i,12)]),n=new Uint32Array(4),r=d=>t[d>>2]>>>(3-(d&3))*8&255,a=d=>n[d>>2]>>>(3-(d&3))*8&255,s=(d,u)=>O0[d*256+u];for(let d=0;d<=16;d+=16)n[0]=t[0]^s(4,r(13))^s(5,r(15))^s(6,r(12))^s(7,r(14))^s(6,r(8)),n[1]=t[2]^s(4,a(0))^s(5,a(2))^s(6,a(1))^s(7,a(3))^s(7,r(10)),n[2]=t[3]^s(4,a(7))^s(5,a(6))^s(6,a(5))^s(7,a(4))^s(4,r(9)),n[3]=t[1]^s(4,a(10))^s(5,a(9))^s(6,a(11))^s(7,a(8))^s(5,r(11)),e[d+0]=s(4,a(8))^s(5,a(9))^s(6,a(7))^s(7,a(6))^s(4,a(2)),e[d+1]=s(4,a(10))^s(5,a(11))^s(6,a(5))^s(7,a(4))^s(5,a(6)),e[d+2]=s(4,a(12))^s(5,a(13))^s(6,a(3))^s(7,a(2))^s(6,a(9)),e[d+3]=s(4,a(14))^s(5,a(15))^s(6,a(1))^s(7,a(0))^s(7,a(12)),t[0]=n[2]^s(4,a(5))^s(5,a(7))^s(6,a(4))^s(7,a(6))^s(6,a(0)),t[1]=n[0]^s(4,r(0))^s(5,r(2))^s(6,r(1))^s(7,r(3))^s(7,a(2)),t[2]=n[1]^s(4,r(7))^s(5,r(6))^s(6,r(5))^s(7,r(4))^s(4,a(1)),t[3]=n[3]^s(4,r(10))^s(5,r(9))^s(6,r(11))^s(7,r(8))^s(5,a(3)),e[d+4]=s(4,r(3))^s(5,r(2))^s(6,r(12))^s(7,r(13))^s(4,r(8)),e[d+5]=s(4,r(1))^s(5,r(0))^s(6,r(14))^s(7,r(15))^s(5,r(13)),e[d+6]=s(4,r(7))^s(5,r(6))^s(6,r(8))^s(7,r(9))^s(6,r(3)),e[d+7]=s(4,r(5))^s(5,r(4))^s(6,r(10))^s(7,r(11))^s(7,r(7)),n[0]=t[0]^s(4,r(13))^s(5,r(15))^s(6,r(12))^s(7,r(14))^s(6,r(8)),n[1]=t[2]^s(4,a(0))^s(5,a(2))^s(6,a(1))^s(7,a(3))^s(7,r(10)),n[2]=t[3]^s(4,a(7))^s(5,a(6))^s(6,a(5))^s(7,a(4))^s(4,r(9)),n[3]=t[1]^s(4,a(10))^s(5,a(9))^s(6,a(11))^s(7,a(8))^s(5,r(11)),e[d+8]=s(4,a(3))^s(5,a(2))^s(6,a(12))^s(7,a(13))^s(4,a(9)),e[d+9]=s(4,a(1))^s(5,a(0))^s(6,a(14))^s(7,a(15))^s(5,a(12)),e[d+10]=s(4,a(7))^s(5,a(6))^s(6,a(8))^s(7,a(9))^s(6,a(2)),e[d+11]=s(4,a(5))^s(5,a(4))^s(6,a(10))^s(7,a(11))^s(7,a(6)),t[0]=n[2]^s(4,a(5))^s(5,a(7))^s(6,a(4))^s(7,a(6))^s(6,a(0)),t[1]=n[0]^s(4,r(0))^s(5,r(2))^s(6,r(1))^s(7,r(3))^s(7,a(2)),t[2]=n[1]^s(4,r(7))^s(5,r(6))^s(6,r(5))^s(7,r(4))^s(4,a(1)),t[3]=n[3]^s(4,r(10))^s(5,r(9))^s(6,r(11))^s(7,r(8))^s(5,a(3)),e[d+12]=s(4,r(8))^s(5,r(9))^s(6,r(7))^s(7,r(6))^s(4,r(3)),e[d+13]=s(4,r(10))^s(5,r(11))^s(6,r(5))^s(7,r(4))^s(5,r(7)),e[d+14]=s(4,r(12))^s(5,r(13))^s(6,r(3))^s(7,r(2))^s(6,r(8)),e[d+15]=s(4,r(14))^s(5,r(15))^s(6,r(1))^s(7,r(0))^s(7,r(13));for(let d=16;d<32;d++)e[d]&=31;let o=(d,u,h)=>{let p=st(u+d>>>0,h);return((s(0,p>>>24)^s(1,p>>>16&255))-s(2,p>>>8&255)>>>0)+s(3,p&255)>>>0},l=(d,u,h)=>{let p=st((u^d)>>>0,h);return(s(0,p>>>24)-s(1,p>>>16&255)+s(2,p>>>8&255)>>>0^s(3,p&255))>>>0},c=(d,u,h)=>{let p=st(u-d>>>0,h);return((s(0,p>>>24)+s(1,p>>>16&255)^s(2,p>>>8&255))>>>0)-s(3,p&255)>>>0};return{blockSize:8,decryptBlock(d,u){let h=Nt(d,u),p=Nt(d,u+4);h=(h^o(p,e[15],e[31]))>>>0,p=(p^c(h,e[14],e[30]))>>>0,h=(h^l(p,e[13],e[29]))>>>0,p=(p^o(h,e[12],e[28]))>>>0,h=(h^c(p,e[11],e[27]))>>>0,p=(p^l(h,e[10],e[26]))>>>0,h=(h^o(p,e[9],e[25]))>>>0,p=(p^c(h,e[8],e[24]))>>>0,h=(h^l(p,e[7],e[23]))>>>0,p=(p^o(h,e[6],e[22]))>>>0,h=(h^c(p,e[5],e[21]))>>>0,p=(p^l(h,e[4],e[20]))>>>0,h=(h^o(p,e[3],e[19]))>>>0,p=(p^c(h,e[2],e[18]))>>>0,h=(h^l(p,e[1],e[17]))>>>0,p=(p^o(h,e[0],e[16]))>>>0,Wa(d,u,p),Wa(d,u+4,h)}}}function G0(i){let n=new Uint32Array(34),r=new Uint32Array([nt(i,0),nt(i,4),nt(i,8),nt(i,12)]);n[0]=3084996963;for(let c=1;c<34;c++)n[c]=n[c-1]+2654435769>>>0;let a=0,s=0,o=0,l=0;for(let c=0;c<3*34;c++)a=n[o]=st(n[o]+a+s>>>0,3),s=r[l]=st(r[l]+a+s>>>0,a+s),o=(o+1)%34,l=l+1&3;return{blockSize:8,decryptBlock(c,d){let u=nt(c,d),h=nt(c,d+4);for(let p=16;p>=1;p--)h=(zn(h-n[2*p+1]>>>0,u)^u)>>>0,u=(zn(u-n[2*p]>>>0,h)^h)>>>0;kt(c,d,u-n[0]>>>0),kt(c,d+4,h-n[1]>>>0)}}}function z0(i){let n=new Uint32Array(44),r=new Uint32Array([nt(i,0),nt(i,4),nt(i,8),nt(i,12)]);n[0]=3084996963;for(let c=1;c<44;c++)n[c]=n[c-1]+2654435769>>>0;let a=0,s=0,o=0,l=0;for(let c=0;c<3*44;c++)a=n[o]=st(n[o]+a+s>>>0,3),s=r[l]=st(r[l]+a+s>>>0,a+s),o=(o+1)%44,l=l+1&3;return{blockSize:16,decryptBlock(c,d){let u=nt(c,d),h=nt(c,d+4),p=nt(c,d+8),x=nt(c,d+12);p=p-n[2*20+3]>>>0,u=u-n[2*20+2]>>>0;for(let y=20;y>=1;y--){let f=x;x=p,p=h,h=u,u=f;let m=st(Math.imul(x,2*x+1>>>0)>>>0,5),C=st(Math.imul(h,2*h+1>>>0)>>>0,5);p=(zn(p-n[2*y+1]>>>0,C)^m)>>>0,u=(zn(u-n[2*y]>>>0,m)^C)>>>0}kt(c,d,u),kt(c,d+4,h-n[0]>>>0),kt(c,d+8,p),kt(c,d+12,x-n[1]>>>0)}}}var Cr=new Uint32Array([164676729,684261344,2225761337,2645389959,2113903587,3559293793,3379405268,2037697683,2245023790,709580549,480340578,3283953565,253699557,1365260079,3331703291,1300230628,2925489140,225635910,4280540810,2983169667,4048093922,1050156610,2348105398,2135685292,2204311427,630653445,1991239556,981021140,1334076496,1550107638,554327832,3331877414,687138854,979413020,3544229476,2124947652,1382451141,2128466219,849419549,2627661958,2163664945,2876179629,1459329875,2335050076,3062191790,3525643021,692746017,3793728083,2920507209,3895111302,2469810436,2571127398,2024244444,3063654475,67397523,601578526,1187701206,803373364,1512192322,409193819,3247490787,132102214,1857587222,755878986,2764877401,932734733,3422196883,1330126149,3942419624,3675335126,2957286944,257165307,1634195880,3522451299,1303025347,1005345112,2880151572,3066876417,953558943,40378901,2402774229,153887614,3217384851,847813932,2236300949,96181059,2110610893,2687406700,4209321957,916570928,873652654,4065850466,1011817841,815982601,1759901009,2623650372,1575815864,1976437192,2522151230,1770785994,607957988,721824663,255561118,14700767,4233978214,3814691464,3229177101,93433576,2387811956,1979594104,795706010,4127924654,2515069837,1721321579,2417851803,4251807281,277916911,3764850136,3669157522,3446489957,3845731604,989021680,1648491597,1175298979,2077177641,2347880928,346734704,361229653,989691198,3539115521,698995190,4021357651,3476784911,3021247324,1715758573,38456007,1504134337,489240231,3696757414,3478604968,67795472,1826101255,2325265996,2899222627,3275657909,3521175613,3005370750,546487571,946547786,1390992728,1483042299,1350697841,1098979478,3812093822,3550458137,3380547062,1761517595,2706417381,1428523362,3949982747,3620326778,2786708894,3169883510,645054579,4026792764,1253549323,344199786,1216063921,2790246854,4136992073,951085685,3716177869,1674613967,4112292254,447009603,3091813012,3466563225,3221018480,3351410124,931419047,2065808947,964641213,1318375729,2462850968,1494608465,2583191991,3382184584,494206303,2963576312,1632497360,3044511466,1497463085,4203790840,871900340,3298186098,1073141072,1285947072,2251352420,1530903510,2107796040,2986550042,69825812,761500422,783364425,379867762,1394891168,2388609138,4184262617,118656448,222616418,2949174573,103899441,3627608014,465837312,976129039,3934487422,3112465277,330975377,3304634697,2799086771,2719337934,2203681675,1808902705,4118404434,565788563,4111951745,410910174,3914001270,725155156,1126031834,2872657957,2597520527,3756667562,1704227811,1648326755,4080299097,2872751749,860268811,1800815678,3336438264,2369920960,2601439500,2297537001,1421996073,2112542075,2373690406,1291130762,1427799242,446324488,4241904057,627069314,3776956099,3070072438,863711271,3083397908,2657079344,1800921940,2911976695,2115397773,1485253225,741328863,3817458886,812879345,136619828,3782834827,2762528123,1532827963,3366465691,1945741688,1933151538,257513278,3923716867,3903174344,2223834884,2564789186,1913265603,1750017434,2486937672,2788622674,2252037795,3514537867,1838897391,175115732,2805806783,2389313577,2257959956,3814405191,2470102376,2291445794,793844775,3724266556,6709942,293372926,1309848596,3267143526,976219152,4099286048,1434005034,1190516823,3470403022,3277856059,1811983174,4021066792,3015921735,1629355747,628896263,4258628738,991221839,599706468,2692084643,143625901,128840024,2006357052,4207591229,3231133901,4150761833,3661949421,746933266,898850723,788888991,1762010360,481344253,2064498118,2165253051,4203911706,1838586391,1732417435,1957461253,17720772,2258884963,4178032032,3489934291,361594115,679117397,3148363375,158260275,563178107,2008378246,2501255929,2797987408,2364151761,3448529596,2748724275,898263293,261856572,3601475931,4264769610,3221255054,3446139695,3807079874,2536737538,113898054,1100804525,730054725,925102474,3411751049,369879767,1565083222,905488203,508456094,235965,1732667520,3021424689,2901681074,3397474995,1516475879,808085445,2346402923,277843876,270679770,2461578379,2134429934,2871460308,40031253,2938260016,3017312954,4172465071,3673681776,3432502199,3915467628,732872692,1895204815,946639190,3456708325,32013734,1827217002,3145452676,3348245536,2637918717,101597638,3612938005,1308867399,406591886,1676587584,769389722,1834793556,2453098671,4192289334,2016941611,1500671090,2176214880,3140036289,1218498061,2797619565,2906869883,1905084778,2649773999,1152499174,88299228,3732729141,3575255947,1644727497,897778449,3379494050,1752139500,2390215528,1675744952,3356465016,2042925565,457992178,1919520125,1580633137,4158217774,2714978623,3705226046,2305758546,1271188090,2798762740,2779344332,200248134,2708077991,1960788151,1310754820,2591385095,59672520,539041348,2340082879,3326099253,407429997,2159915064,509774108,1681727751,3204765432,554249356,4131713929,125321294,2071506360,2730831187,1108703934,2720349742,2079585454,2163578105,2503054567,2011927277,3011602736,3666711350,3208934505,4067267715,4000296661,1899434549,3728891763,3034947395,2109615438,758624645,1239194211,2562956696,318884258,949689279,202922125,2753675706,2057537116,1910539608,1012726954,2099485860,43506141,3621529648,1261928491,1948822356,2934833991,1262467973,1764699912,323901326,920248511,2928369615,3988340431,723985550,386839023,2110095318,511053590,2970838529,2253265819,3622466329,985166269,3483686767,3810252674,230601833,2881052769,1399912541,4289756727,3660632315,3955849142,194556943,978128870,3746546283,362607146,3264796386,729345898,1638484672,2874544519,351183088,3742187876,430928110]);function V0(i){let e=new Uint32Array(40),t=new Uint32Array(15);for(let s=0;s<4;s++)t[s]=nt(i,s*4);t[4]=4;for(let s=0;s<4;s++){for(let o=0;o<15;o++)t[o]=(t[o]^st((t[(o+8)%15]^t[(o+13)%15])>>>0,3)^4*o+s)>>>0;for(let o=0;o<4;o++)for(let l=0;l<15;l++)t[l]=st(t[l]+Cr[(t[(l+14)%15]>>>0)%512]>>>0,9);for(let o=0;o<10;o++)e[10*s+o]=t[4*o%15]}for(let s=5;s<37;s+=2){let o=(e[s]|3)>>>0,l=((~o^o<<1)&(~o^o>>>1)&2147483646)>>>0;l&=l>>>1,l&=l>>>2,l&=l>>>4,l|=l<<1,l|=l<<2,l|=l<<4,l&=2147483644,o=(o^st(Cr[265+(e[s]&3)],e[s-1])&l)>>>0,e[s]=o}let n=s=>Cr[s&511],r=s=>Cr[s&255],a=s=>Cr[(s&255)+256];return{blockSize:16,decryptBlock(s,o){let l=nt(s,o),c=nt(s,o+4),d=nt(s,o+8),u=nt(s,o+12);l=l+e[36]>>>0,c=c+e[37]>>>0,d=d+e[38]>>>0,u=u+e[39]>>>0;for(let h=0;h<8;h++){d=(d^r(u))+a(u>>>8)>>>0,c=c+r(u>>>16)>>>0,u=zn(u,24),l=(l^a(u))>>>0,h%4===0&&(u=u+l>>>0),h%4===1&&(u=u+d>>>0);let p=u;u=d,d=c,c=l,l=p}for(let h=0;h<16;h++){let p=zn(u,13),x=st(Math.imul(u,e[35-2*h])>>>0,10),y=p+e[34-2*h]>>>0,f=st((n(y)^zn(x,5)^x)>>>0,x);c=c-st(y,zn(x,5))>>>0,h<8?(d=d-f>>>0,l=(l^x)>>>0):(l=l-f>>>0,d=(d^x)>>>0),u=d,d=c,c=l,l=p}for(let h=0;h<8;h++){h%4===2&&(u=u-l>>>0),h%4===3&&(u=u-d>>>0),d=(d^a(u))>>>0,c=c-r(u>>>24)>>>0;let p=st(u,24);l=(l-a(u>>>16)>>>0^r(p))>>>0,u=d,d=c,c=l,l=p}l=l-e[0]>>>0,c=c-e[1]>>>0,d=d-e[2]>>>0,u=u-e[3]>>>0,kt(s,o,l),kt(s,o+4,c),kt(s,o+8,d),kt(s,o+12,u)}}}function Gn(i,e){let t=(i&65535)*(e&65535);if(t!==0){let n=t&65535,r=t>>>16;return n-r+(n<r?1:0)&65535}return 1-i-e&65535}function Ga(i){let e=i&65535;for(let t=0;t<15;t++)e=Gn(e,e),e=Gn(e,i);return e}function W0(i){let n=new Uint16Array(52);for(let a=0;a<8;a++)n[a]=i[2*a]<<8|i[2*a+1];for(let a=8;a<52;a++){let s=Math.floor(a/8)*8-8;n[a]=(n[s+(a+1)%8]<<9|n[s+(a+2)%8]>>>7)&65535}let r=new Uint16Array(52);for(let a=0;a<8;a++)r[a*6+0]=Ga(n[(8-a)*6+0]),r[a*6+1]=-n[(8-a)*6+1+(a>0?1:0)]&65535,r[a*6+2]=-n[(8-a)*6+2-(a>0?1:0)]&65535,r[a*6+3]=Ga(n[(8-a)*6+3]),r[a*6+4]=n[(7-a)*6+4],r[a*6+5]=n[(7-a)*6+5];return r[8*6+0]=Ga(n[0]),r[8*6+1]=-n[1]&65535,r[8*6+2]=-n[2]&65535,r[8*6+3]=Ga(n[3]),{blockSize:8,decryptBlock(a,s){let o=a[s]<<8|a[s+1],l=a[s+2]<<8|a[s+3],c=a[s+4]<<8|a[s+5],d=a[s+6]<<8|a[s+7];for(let u=0;u<8;u++){o=Gn(o,r[u*6+0]),l=l+r[u*6+1]&65535,c=c+r[u*6+2]&65535,d=Gn(d,r[u*6+3]);let h=o^c;h=Gn(h,r[u*6+4]);let p=h+(l^d)&65535;p=Gn(p,r[u*6+5]),h=h+p&65535,o^=p,d^=h,h^=l,l=c^p,c=h}o=Gn(o,r[8*6+0]),c=c+r[8*6+1]&65535,l=l+r[8*6+2]&65535,d=Gn(d,r[8*6+3]),a[s]=o>>>8,a[s+1]=o&255,a[s+2]=c>>>8,a[s+3]=c&255,a[s+4]=l>>>8,a[s+5]=l&255,a[s+6]=d>>>8,a[s+7]=d&255}}}var Ed=[[4,10,9,2,13,8,0,14,6,11,1,12,7,15,5,3],[14,11,4,12,6,13,15,10,2,3,8,1,0,7,5,9],[5,8,1,13,10,3,4,2,14,15,12,7,6,0,9,11],[7,13,10,1,0,8,9,15,14,4,6,12,11,2,5,3],[6,12,7,1,5,15,13,8,4,10,9,14,0,3,11,2],[4,11,10,0,7,2,1,13,3,6,8,5,9,12,15,14],[13,11,4,1,3,15,5,9,0,10,14,7,6,8,2,12],[1,15,13,0,5,7,10,4,9,2,3,14,6,11,8,12]],za=(()=>{let i=[new Uint32Array(256),new Uint32Array(256),new Uint32Array(256),new Uint32Array(256)];for(let e=0;e<4;e++)for(let t=0;t<256;t++){let n=Ed[2*e][t&15]|Ed[2*e+1][t>>>4]<<4;i[e][t]=st(n,11+8*e)}return i})();function q0(i){let e=new Uint32Array(8);for(let n=0;n<8;n++)e[n]=nt(i,n*4);let t=n=>(za[3][n>>>24]^za[2][n>>>16&255]^za[1][n>>>8&255]^za[0][n&255])>>>0;return{blockSize:8,decryptBlock(n,r){let a=nt(n,r),s=nt(n,r+4);s^=t(a+e[0]>>>0),a^=t(s+e[1]>>>0),s^=t(a+e[2]>>>0),a^=t(s+e[3]>>>0),s^=t(a+e[4]>>>0),a^=t(s+e[5]>>>0),s^=t(a+e[6]>>>0),a^=t(s+e[7]>>>0);for(let o=0;o<3;o++)s^=t(a+e[7]>>>0),a^=t(s+e[6]>>>0),s^=t(a+e[5]>>>0),a^=t(s+e[4]>>>0),s^=t(a+e[3]>>>0),a^=t(s+e[2]>>>0),s^=t(a+e[1]>>>0),a^=t(s+e[0]>>>0);kt(n,r,s>>>0),kt(n,r+4,a>>>0)}}}function vd(i,e){switch(i&7){case 0:return N0(e);case 1:return U0(e);case 2:return H0(e);case 3:return G0(e);case 4:return z0(e);case 5:return V0(e);case 6:return W0(e);case 7:return q0(e);default:throw new Error(`Unsupported ModulusCipher algorithm: ${i&7}`)}}function Va(i,e,t,n){let r=n-n%i.blockSize;for(let a=0;a<r;a+=i.blockSize)i.decryptBlock(e,t+a)}function Ki(i){if(i.length<34)throw new Error(`ModulusCipher payload too short: ${i.length}`);let e=new Uint8Array(i),t=vd(e[1],F0),n=e.length-34,r=1024-1024%t.blockSize;n>4*r&&Va(t,e,2+Math.floor(n/2),r),n>r&&(Va(t,e,e.length-r,r),Va(t,e,2,r));let a=vd(e[0],e.subarray(2,34));return Va(a,e,34,n),e.subarray(34)}var le=256,Be=100,Wo=255,X0=[209,115,82,246,210,154,203,39,62,175,89,49,55,179,231,162],$0=94,Y0=61,j0=[252,207,171];function qo(i){let e=new Uint8Array(i.length),t=$0;for(let n=0;n<i.length;n++)e[n]=(i[n]^X0[n%16])-t&255,t=i[n]+Y0&255;return e}function K0(i){for(let e=0;e<i.length;e++)i[e]^=j0[e%3];return i}var Zt=le*le;function J0(i,e,t,n,r){return i.length>=4&&i[0]===e&&i[1]===t&&i[2]===n&&i[3]===r}function Ad(i,e,t,n,r){return J0(i,e,t,n,r)?Ki(i.subarray(4)):qo(i)}function Td(i){let e=Ad(i,77,65,80,1),t=2,n=e.slice(t,t+Zt);t+=Zt;let r=e.slice(t,t+Zt);t+=Zt;let a=e.slice(t,t+Zt);return{mapNumber:e[1],layer1:n,layer2:r,alpha:a}}function Rd(i){let e=K0(Ad(i,65,84,84,1)),t=new Uint16Array(Zt),n=e.length===Zt*2+4,r=new DataView(e.buffer,e.byteOffset,e.byteLength);for(let a=0;a<Zt;a++)t[a]=n?r.getUint16(4+a*2,!0):e[4+a];return t}var zt={SAFEZONE:1,NOMOVE:4,NOGROUND:8,WATER:16},Go=4,Z0=1080,Q0=1.5,_d=54,ey=-500;function Bd(i){let e=new Float32Array(Zt);if(i.length>=Go+_d+Zt*3){let n=Go+_d;for(let r=0;r<Zt;r++){let a=n+r*3;e[r]=(i[a+2]|i[a+1]<<8|i[a]<<16)+ey}return e}let t=Go+Z0;for(let n=0;n<Zt;n++)e[n]=i[t+n]*Q0;return e}var Vo=30,ty=Vo+2;function Ld(i){let e=qo(i),t=new DataView(e.buffer,e.byteOffset,e.byteLength),n=e[0]>=1?ty:Vo,r=t.getInt16(2,!0),a=[],s=4;for(let o=0;o<r&&s+Vo<=e.length;o++,s+=n)a.push({type:t.getInt16(s,!0),position:[t.getFloat32(s+2,!0),t.getFloat32(s+6,!0),t.getFloat32(s+10,!0)],angle:[t.getFloat32(s+14,!0),t.getFloat32(s+18,!0),t.getFloat32(s+22,!0)],scale:t.getFloat32(s+26,!0)});return{mapNumber:e[1],objects:a}}var ny=10,Md=12,iy=14,qa=32,ry=16,ay=20,sy=8,oy=64;function zo(i,e){let t=e;for(;t<e+qa&&i[t]!==0;)t++;return new TextDecoder("latin1").decode(i.subarray(e,t))}function ly(i){if(i[0]!==66||i[1]!==77||i[2]!==68)throw new Error("Not a BMD file");let e=i[3];if(e===ny)return i.subarray(4);if(e===Md||e===iy){let t=new DataView(i.buffer,i.byteOffset,i.byteLength).getInt32(4,!0),n=i.subarray(8,8+t);return e===Md?qo(n):Ki(n)}throw new Error(`BMD version ${e} is not supported yet`)}function Dd(i){let e=ly(i),t=new DataView(e.buffer,e.byteOffset,e.byteLength),n=0,r=zo(e,n);n+=qa;let a=t.getInt16(n,!0);n+=2;let s=t.getInt16(n,!0);n+=2;let o=t.getInt16(n,!0);n+=2;let l=[];for(let u=0;u<a;u++){let h=t.getInt16(n,!0),p=t.getInt16(n+2,!0),x=t.getInt16(n+4,!0),y=t.getInt16(n+6,!0),f=t.getInt16(n+8,!0);n+=10;let m=[];for(let A=0;A<h;A++,n+=ry)m.push({node:t.getInt16(n,!0),position:[t.getFloat32(n+4,!0),t.getFloat32(n+8,!0),t.getFloat32(n+12,!0)]});let C=[];for(let A=0;A<p;A++,n+=ay)C.push({node:t.getInt16(n,!0),normal:[t.getFloat32(n+4,!0),t.getFloat32(n+8,!0),t.getFloat32(n+12,!0)]});let g=[];for(let A=0;A<x;A++,n+=sy)g.push([t.getFloat32(n,!0),t.getFloat32(n+4,!0)]);let _=[];for(let A=0;A<y;A++,n+=oy){let I={corners:t.getInt8(n),vertex:[],normal:[],texCoord:[]};for(let S=0;S<4;S++)I.vertex.push(t.getInt16(n+2+S*2,!0)),I.normal.push(t.getInt16(n+10+S*2,!0)),I.texCoord.push(t.getInt16(n+18+S*2,!0));_.push(I)}let R=zo(e,n);n+=qa,l.push({texture:f,textureName:R,vertices:m,normals:C,texCoords:g,triangles:_})}let c=[];for(let u=0;u<o;u++){let h=t.getInt16(n,!0),p=e[n+2]!==0;n+=3,p&&h>0&&(n+=h*12),c.push({numKeys:h,lockPositions:p})}let d=[];for(let u=0;u<s;u++){let h=e[n]!==0;if(n+=1,h){d.push({dummy:!0,parent:-1,frames:[]});continue}let p=zo(e,n);n+=qa;let x=t.getInt16(n,!0);n+=2;let y=[];for(let f=0;f<o;f++){let m=c[f].numKeys,C=new Float32Array(m*3),g=new Float32Array(m*3);for(let _=0;_<m*3;_++)C[_]=t.getFloat32(n+_*4,!0);n+=m*12;for(let _=0;_<m*3;_++)g[_]=t.getFloat32(n+_*4,!0);n+=m*12,y.push({positions:C,rotations:g})}d.push({dummy:!1,name:p,parent:x,frames:y})}return{name:r,meshes:l,actions:c,bones:d}}var wd=2,cy=10,dy=32;function Xa(i){let e=i[0],t=i[2],n=i[12]|i[13]<<8,r=i[14]|i[15]<<8,a=i[16],s=i[17];if(t!==wd&&t!==cy)throw new Error(`TGA type ${t} is not supported`);let o=a/8,l=new Uint8Array(n*r*4),c=18+e,d=0,u=p=>{l[d]=i[p+2],l[d+1]=i[p+1],l[d+2]=i[p],l[d+3]=o===4?i[p+3]:255,d+=4},h=n*r*4;if(t===wd)for(;d<h;)u(c),c+=o;else for(;d<h;){let p=i[c++],x=(p&127)+1;if(p&128){for(let y=0;y<x;y++)u(c);c+=o}else for(let y=0;y<x;y++)u(c),c+=o}return s&dy||uy(l,n,r),{width:n,height:r,pixels:l}}function uy(i,e,t){let n=e*4,r=new Uint8Array(n);for(let a=0;a<t>>1;a++){let s=a*n,o=(t-1-a)*n;r.set(i.subarray(s,s+n)),i.copyWithin(s,o,o+n),i.set(r,o)}}var hy="HenryN Mu Online";var py=hy;function Id(){return py}var my=["title","placeholder","aria-label","data-hint"];var fy=8e3,xy=4e3,Pd="en",gy=new Map,yy=[],$a=new Map;var by=new Map,Sy=/%(?:I64d|lld|[-+ #0]*\d*(?:\.\d+)?[dsfuxXlc])/g,Cy="";function Fd(i){if(Pd==="en")return null;let e=i.trim();if(!e||e.length>xy||!/[A-Za-z]/.test(e))return null;let t=$a.get(e);if(t!==void 0)return t;let n=by.get(Pd)?.get(e)??gy.get(e)??null;if(n===null)for(let{regex:r,template:a}of yy){let s=r.exec(e);if(!s)continue;let o=1;n=a.replace(Sy,()=>s[o++]??"").replaceAll(Cy,"%");break}if(n!==null){n=n.replaceAll("{game}",Id());let r=i.match(/^\s*/)[0],a=i.match(/\s*$/)[0];n=r+n+a}return $a.size>fy&&$a.clear(),$a.set(e,n),n}var bS={subtree:!0,childList:!0,characterData:!0,attributes:!0,attributeFilter:[...my]};function Nd(i){return new Proxy(i,{get(e,t,n){let r=Reflect.get(e,t,n);return typeof r=="string"?Fd(r)??r:r}})}var kd='"DejaVu Sans"',Ud="geometricPrecision";var ES=Promise.resolve();async function Od(i,e={}){let t=e.waits??[250,1e3],n=e.withinMs??4e3,r=e.now??(()=>performance.now()),a=e.sleep??(o=>new Promise(l=>{setTimeout(l,o)})),s=r();for(let o=0;;o++)try{return await i()}catch(l){if(e.onFailure?.(),o>=t.length||r()-s+t[o]>n)throw l;await a(t[o])}}function Hd(i=1500,e={}){let t=e.now??(()=>performance.now()),n=e.sleep??(o=>new Promise(l=>{setTimeout(l,o)})),r=Symbol("late"),a,s=!1;return{async wait(o,l){if(!l)return o;let c=l.then(async()=>{a??=t()+i;let u=a-t();return u>0&&await n(u),r}),d=await Promise.race([o,c]);return d!==r?d:(s=!0,null)},gaveUp:()=>s}}function Gd(i=2e3,e=6e4,t=()=>performance.now()){let n=new Map;return{failed(r){let a=n.get(r),s=a?Math.min(a.waitMs*2,e):i;n.set(r,{waitMs:s,until:t()+s})},loaded(r){n.delete(r)},hasFailed:r=>n.has(r),mustWait:r=>t()<(n.get(r)?.until??0)}}function zd(i,e={}){let t=e.drainGapMs??50,n=e.drainStartDelayMs??100,r=e.keep??(()=>!0),a=e.schedule??((g,_)=>{setTimeout(g,_)}),s=new Map,o=new Map,l=new Map,c=[],d=!1,u=!1,h=!1,p=0,x=()=>{if(p===0)for(let g of c.splice(0))g()},y=g=>{u||h||d||p>0||o.size===0||(h=!0,a(()=>{h=!1,f()},g))},f=async()=>{if(!(u||d||p>0||o.size===0)){u=!0;try{for(;!d&&p===0&&o.size>0;){let g=o.entries().next();if(g.done)break;let[_,R]=g.value;o.delete(_),R.start(!1),await R.promise.catch(()=>{}),!d&&p===0&&o.size>0&&await new Promise(A=>a(A,t))}}finally{u=!1,!d&&p===0&&o.size>0&&y(t)}}},m=(g,_)=>{_&&p++;let R;try{R=i(g)}catch(I){R=Promise.reject(I)}let A={promise:void 0,isUrgent:_},w=R.then(I=>(!r(I)&&s.get(g)===w&&s.delete(g),l.get(g)===A&&l.delete(g),A.isUrgent&&(p--,x(),y(t)),I),I=>{throw s.get(g)===w&&s.delete(g),l.get(g)===A&&l.delete(g),A.isUrgent&&(p--,x(),y(t)),I});return A.promise=w,s.set(g,w),l.set(g,A),w},C=g=>{let _=l.get(g);!_||_.isUrgent||(_.isUrgent=!0,p++)};return{prepare(g,_=!1){if(o.has(g)&&(_||!d&&p===0)){let R=o.get(g);return o.delete(g),R.start(_),R.promise}if(_&&l.has(g))return C(g),l.get(g).promise;if(s.has(g))return s.get(g);if(!_&&(d||p>0)){let R,A,w=new Promise((I,S)=>{R=I,A=S});return s.set(g,w),o.set(g,{promise:w,start:I=>{let S=m(g,I);s.set(g,w),S.then(v=>{!r(v)&&s.get(g)===w&&s.delete(g),R(v)},v=>{s.get(g)===w&&s.delete(g),A(v)})}}),w}return m(g,_)},setDeferred(g){d=g,g||y(n)},hasActiveUrgent(){return p>0},waitForUrgent(){return p===0?Promise.resolve():new Promise(g=>c.push(g))},clearCache(){s.clear(),o.clear(),l.clear(),p=0,x()},pendingUrgentCount(){return p},queuedCount(){return o.size}}}function Vd(i){return i.replace(/(?<![\w.-])([-+]?)(\d*\.?\d+)rem\b/g,(e,t,n)=>`calc(${t==="-"?"-":""}${n} * var(--rml-rem, 12px))`)}function Wd(i){return i.replace(/calc\(100(v[hw]) - (\d+px)\)/g,"calc(100$1 / var(--root-scale, 1) - $2)")}function qd(i){return[...i.matchAll(/([\w-]+)\(([^()]*)\)\s*((?:border|padding|content)-box)?/g)].map(([,e,t,n])=>({kind:e,args:t,area:n??""}))}function Xd(i,e){return i.replace(/^background:\s*|\s*;\s*$/g,"").replace(/,(?![^(]*\))/g,e?` ${e},`:",")+(e?` ${e}`:"")}function $d(i,e,t){let[n,r,a]=i;return`background: ${At(n)} left top / ${e}px 100% no-repeat, ${At(a)} right top / ${t}px 100% no-repeat, ${At(r)} ${e}px top / calc(100% - ${e+t}px) 100% no-repeat;`}function At(i){return i?`url("${i}")`:"none"}function Yd(i){let e=Number.parseFloat(i.trim().replace(/x$/i,""));return Number.isFinite(e)&&e>0?e:1}function jd(i,e,t,n,r=1){let a=Number.isFinite(r)&&r>0?r:1,s=o=>Math.round(o/a*100)/100;return[s(i),s(e),s(t),s(n)]}function Kd(i){let e=i.trim().toLowerCase();if(!e||e==="white"||e==="#fff"||e==="#ffffff")return"";let t=255,n=255,r=255,a=/^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(e);if(a){let m=a[1].length===3?a[1].split("").map(C=>C+C).join(""):a[1];t=Number.parseInt(m.slice(0,2),16),n=Number.parseInt(m.slice(2,4),16),r=Number.parseInt(m.slice(4,6),16)}else{let m=/^rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)/.exec(e);if(!m)return"";t=Math.min(255,Number(m[1])),n=Math.min(255,Number(m[2])),r=Math.min(255,Number(m[3]))}if(t===255&&n===255&&r===255)return"";let s=t/255,o=n/255,l=r/255,c=Math.max(s,o,l),d=Math.min(s,o,l),u=c-d,h=Math.max(.15,Math.min(1.5,(s*.299+o*.587+l*.114)/.65));if(u<.12)return`filter: brightness(${Math.max(.15,Math.min(1,(s+o+l)/3)).toFixed(2)});`;let p=0;c===s?p=(o-l)/u%6*60:c===o?p=((l-s)/u+2)*60:p=((s-o)/u+4)*60,p<0&&(p+=360);let x=p-38;x>180&&(x-=360),x<-180&&(x+=360);let y=c===0?0:u/c;return`filter: sepia(1) saturate(${Math.max(1,Math.min(8,1+y*5)).toFixed(2)}) hue-rotate(${Math.round(x)}deg) brightness(${h.toFixed(2)});`}var Xo="s6",vy=[];function An(){return Xo}function Ya(i){vy.push(i)}function $o(i){return Xo==="s6"||!i.startsWith("/data/")||i.startsWith("/data/s9/")||i.startsWith("/data/classic/")||i.startsWith("/data/arena/")?i:`/data/${Xo}/${i.slice(6)}`}var Qd={sx:1,sy:1,r0:0,r1:0,tx:0,ty:0},Er=32,_y=1e4,My=16,wy=2e5,Jd=20,Qa=class i{constructor(e,t=0,n=e.length){this.data=e;this.at=t;this.end=n}u8(){if(this.at>=this.end)throw new RangeError("cut short");return this.data[this.at++]}u16(){return this.u8()|this.u8()<<8}s16(){return this.u16()<<16>>16}u32(){return this.u16()+this.u16()*65536}skip(e){if(e>this.end-this.at)throw new RangeError("cut short");this.at+=e}part(e){let t=this.at;return this.skip(e),new i(this.data,t,this.at)}text(e){let t=this.at;return this.skip(e),new TextDecoder().decode(this.data.subarray(t,this.at)).replace(/\0+$/,"")}zeroEnded(){let e=this.at;for(;this.u8()!==0;);return new TextDecoder().decode(this.data.subarray(e,this.at-1))}get left(){return this.end-this.at}},di=class{constructor(e){this.bytes=e}bit=0;current=0;unsigned(e){let t=0;for(let n=0;n<e;n++)this.bit===0&&(this.current=this.bytes.u8()),t=t*2+(this.current>>7-this.bit&1),this.bit=this.bit+1&7;return t}signed(e){let t=this.unsigned(e);return e>0&&t>=2**(e-1)?t-2**e:t}align(){this.bit=0}};function Za(i){let e=new di(i),t=e.unsigned(5),n=e.signed(t)/20,r=e.signed(t)/20,a=e.signed(t)/20,s=e.signed(t)/20;return{xMin:n,yMin:a,xMax:r,yMax:s}}function jo(i){let e=new di(i),t={...Qd};if(e.unsigned(1)){let r=e.unsigned(5);t.sx=e.signed(r)/65536,t.sy=e.signed(r)/65536}if(e.unsigned(1)){let r=e.unsigned(5);t.r0=e.signed(r)/65536,t.r1=e.signed(r)/65536}let n=e.unsigned(5);return t.tx=e.signed(n)/20,t.ty=e.signed(n)/20,t}function Ay(i){let e=new di(i),t=e.unsigned(1)+e.unsigned(1),n=e.unsigned(4);for(let r=0;r<t*4;r++)e.unsigned(n)}function eu(i,e,t){let n=e>=32?4:3,r=i.u8();r===255&&e>=22&&(r=i.u16());let a=[];for(let s=0;s<r;s++){let o=i.u8();if(o===0)i.skip(n),a.push(-1);else if(o===16||o===18||o===19)jo(i),i.skip((i.u8()&15)*(1+n)+(o===19?2:0)),a.push(-1);else if(o>=64&&o<=67){let l=i.u16();a.push(t.length),t.push({bitmap:l,matrix:jo(i),extent:null})}else throw new RangeError(`fill ${o}`)}return a}function Zd(i,e){let t=i.u8();t===255&&e>=22&&(t=i.u16()),i.skip(t*(2+(e>=32?4:3)))}function Ty(i,e,t,n){let r=n;Zd(i,e);let a=new di(i),s=a.unsigned(4),o=a.unsigned(4),l=0,c=0,d=0,u=0,h=(x,y,f)=>{let m=t[r[x-1]??-1];if(!m)return;let C=y/20,g=f/20,_=m.extent;m.extent=_?{xMin:Math.min(_.xMin,C),yMin:Math.min(_.yMin,g),xMax:Math.max(_.xMax,C),yMax:Math.max(_.yMax,g)}:{xMin:C,yMin:g,xMax:C,yMax:g}},p=()=>{h(d,l,c),h(u,l,c)};for(let x=0;x<wy;x++){if(!a.unsigned(1)){let m=a.unsigned(5);if(m===0)return;if(m&1){let C=a.unsigned(5);l=a.signed(C),c=a.signed(C)}m&2&&(d=a.unsigned(s)),m&4&&(u=a.unsigned(s)),m&8&&a.unsigned(o),m&16&&e>=22&&(r=eu(i,e,t),Zd(i,e),a=new di(i),s=a.unsigned(4),o=a.unsigned(4));continue}let y=a.unsigned(1)===1,f=a.unsigned(4)+2;p(),y?a.unsigned(1)?(l+=a.signed(f),c+=a.signed(f)):a.unsigned(1)?c+=a.signed(f):l+=a.signed(f):(l+=a.signed(f),c+=a.signed(f),p(),l+=a.signed(f),c+=a.signed(f)),p()}}function Ry(i,e,t){let n=i.u8();e===70&&i.u8();let r={depth:i.u16(),charId:0,name:"",matrix:{...Qd},frame:t,hasCharacter:!1,hasMatrix:!1,clipDepth:0};return n&2&&(r.charId=i.u16(),r.hasCharacter=!0),n&4&&(r.matrix=jo(i),r.hasMatrix=!0),n&8&&Ay(i),n&16&&i.skip(2),n&32&&(r.name=i.zeroEnded()),n&64&&(r.clipDepth=i.u16()),r}function By(i){let e=i.u16(),t=Za(i),n=i.u8(),r=i.u8(),a={bounds:t,fontHeight:0,align:0,leftMargin:0,rightMargin:0,leading:0,multiline:(n&32)!==0};return n&1&&i.skip(2),r&128&&i.zeroEnded(),(n&1||r&128)&&(a.fontHeight=i.u16()/20),n&4&&i.skip(4),n&2&&i.skip(2),r&32&&(a.align=i.u8(),a.leftMargin=i.u16()/20,a.rightMargin=i.u16()/20,i.skip(2),a.leading=i.s16()/20),[e,a]}function Ji(i,e){return{sx:i.sx*e.sx+i.r1*e.r0,r1:i.sx*e.r1+i.r1*e.sy,r0:i.r0*e.sx+i.sy*e.r0,sy:i.r0*e.r1+i.sy*e.sy,tx:i.sx*e.tx+i.r1*e.ty+i.tx,ty:i.r0*e.tx+i.sy*e.ty+i.ty}}function Yo(i,e){let t=[],n=[];for(let r of[e.xMin,e.xMax])for(let a of[e.yMin,e.yMax])t.push(i.sx*r+i.r1*a+i.tx),n.push(i.r0*r+i.sy*a+i.ty);return{xMin:Math.min(...t),yMin:Math.min(...n),xMax:Math.max(...t),yMax:Math.max(...n)}}var Ly=(i,e)=>i?{xMin:Math.min(i.xMin,e.xMin),yMin:Math.min(i.yMin,e.yMin),xMax:Math.max(i.xMax,e.xMax),yMax:Math.max(i.yMax,e.yMax)}:e,ja=i=>({x:i.xMin,y:i.yMin,width:i.xMax-i.xMin,height:i.yMax-i.yMin,hasSize:!0}),Ka=(i,e,t)=>Math.max(e,Math.min(i,t));function Ja(i,e){let t=new Map,n=0;for(let r=1;r<=e;r++){for(let a of i.removals)a.frame===r&&t.delete(a.depth);for(;n<i.placements.length&&i.placements[n].frame<=r;n++){let a=i.placements[n],s=t.get(a.depth);a.hasCharacter?t.set(a.depth,{...a,matrix:!a.hasMatrix&&s?s.matrix:a.matrix,name:!a.name&&s?.charId===a.charId?s.name:a.name}):s&&t.set(a.depth,{...s,matrix:a.hasMatrix?a.matrix:s.matrix,clipDepth:a.clipDepth||s.clipDepth,name:a.name||s.name})}}return[...t.values()].sort((r,a)=>r.depth-a.depth)}function Vn(i,e){return e.startsWith("/")?e.slice(1):i&&e?`${i}/${e}`:i+e}var es=class{canvas;roots;timelines=new Map;children=new Map;shapes=new Map;pictures=new Map;grids=new Map;texts=new Map;constructor(e){let t=String.fromCharCode(...e.subarray(0,3));if(t!=="GFX"&&t!=="FWS")throw new Error("not a frame");let r=new Qa(e,4).u32();if(r>e.length||r<12)throw new RangeError("cut short");let a=new Qa(e,8,r);this.canvas=ja(Za(a)),a.skip(4);let s={placements:[],removals:[],labels:new Map,frames:0};if(this.readTags(a,s,0),this.roots=Ja(s,1),!this.roots.length||this.canvas.width<=0||this.canvas.height<=0)throw new Error("an empty frame")}readTags(e,t,n){if(n>My)throw new RangeError("nested too deep");let r=1;for(let a=0;e.left>=2;a++){if(a>_y)throw new RangeError("too many parts");let s=e.u16(),o=s>>6,l=s&63;l===63&&(l=e.u32());let c=e.part(l);if(o===0)return;if(o===1)t.frames=r++;else if(o===5||o===28)o===5&&c.skip(2),t.removals.push({depth:c.u16(),frame:r});else if(o===43){let d=c.zeroEnded();d&&!t.labels.has(d)&&t.labels.set(d,r)}else if(o===26||o===70)t.placements.push(Ry(c,o,r));else if(o===39){let d=c.u16();c.skip(2);let u={placements:[],removals:[],labels:new Map,frames:0};this.readTags(c,u,n+1),this.timelines.set(d,u),this.children.set(d,Ja(u,1))}else if(o===2||o===22||o===32){let d=c.u16(),u={bounds:Za(c),fills:[]};this.shapes.set(d,u);try{Ty(c,o,u.fills,eu(c,o,u.fills))}catch(h){if(!(h instanceof RangeError))throw h}}else if(o===78)this.grids.set(c.u16(),Za(c));else if(o===37){let[d,u]=By(c);this.texts.set(d,u)}else if(o===1009){let d=c.u16();c.skip(4);let u=c.u16(),h=c.u16();c.text(c.u8());let p=c.text(c.u8()).replace(/\.\w+$/,"");p&&u>0&&h>0&&this.pictures.set(d,{name:p,wholeWidth:u,wholeHeight:h,x:0,y:0,width:u,height:h})}else if(o===1008){let d=c.u16(),u=this.pictures.get(c.u16()),h=c.u16(),p=c.u16(),x=c.u16(),y=c.u16();u&&x>h&&y>p&&this.pictures.set(d,{...u,x:u.x+h,y:u.y+p,width:x-h,height:y-p})}}}resolve(e){let t=this.roots,n=null,r=-1;for(let a of e.split("/").filter(Boolean)){let s=t?.find(o=>/^@\d+$/.test(a)?o.depth===Number(a.slice(1)):o.name===a);if(!s)return null;n={placement:s,world:n?Ji(n.world,s.matrix):s.matrix,grid:this.grids.get(r)??null},r=s.charId,t=this.children.get(s.charId)}return n}boundsOf(e,t,n,r){if(n<=0)return null;let a=this.shapes.get(e.charId)?.bounds??(r?this.texts.get(e.charId)?.bounds:void 0);if(a)return Yo(t,a);let s=null;for(let o of this.children.get(e.charId)??[]){let l=this.boundsOf(o,Ji(t,o.matrix),n-1,r);l&&(s=Ly(s,l))}return s}find(e){let t=this.resolve(e);if(!t)return null;let n=this.boundsOf(t.placement,t.world,Er,!1)??this.boundsOf(t.placement,t.world,Er,!0);return n?ja(n):{x:t.world.tx,y:t.world.ty,width:0,height:0,hasSize:!1}}findAnchor(e,t){let n=null;for(let r of t.split("+").filter(Boolean).concat(t?[]:[""])){let a=this.find(Vn(e,r));if(!a)return null;if(!n){n=a;continue}let s=Math.min(n.x,a.x),o=Math.min(n.y,a.y);n={x:s,y:o,width:Math.max(n.x+n.width,a.x+a.width)-s,height:Math.max(n.y+n.height,a.y+a.height)-o,hasSize:n.hasSize||a.hasSize}}return n}textStyle(e){let t=this.resolve(e);if(!t)return null;let n=(s,o)=>{let l=this.texts.get(s.charId);if(!l)return null;let c=Math.hypot(o.sx,o.r1),d=Math.hypot(o.r0,o.sy);return{fontHeight:l.fontHeight*d,align:l.align,leftMargin:l.leftMargin*c,rightMargin:l.rightMargin*c,leading:l.leading*d,multiline:l.multiline,box:ja(Yo(o,l.bounds))}},r=n(t.placement,t.world);if(r)return r;let a=this.children.get(t.placement.charId)?.find(s=>s.name==="textField"&&this.texts.has(s.charId));return a?n(a,Ji(t.world,a.matrix)):null}collect(e,t,n,r,a){let{placement:s,world:o,grid:l}=e;if(t<=0||s.name&&n.has(s.name)||r.has(s))return;let c=this.shapes.get(s.charId);if(!c){let d=this.grids.get(s.charId)??null;for(let u of this.children.get(s.charId)??[])this.collect({placement:u,world:Ji(o,u.matrix),grid:d},t-1,n,r,a);return}for(let d of c.fills){let u=this.pictures.get(d.bitmap),h=d.extent??c.bounds,p=h.xMax-h.xMin,x=h.yMax-h.yMin;if(!u||p<=0||x<=0)continue;let y=Math.abs(d.matrix.sx)/Jd,f=Math.abs(d.matrix.sy)/Jd,m={left:0,top:0,right:0,bottom:0};if(l){let C=(u.width-1)/2,g=(u.height-1)/2,_=y||1,R=f||1;m.left=Ka((l.xMin-h.xMin)/_,0,C),m.right=Ka((h.xMax-l.xMax)/_,0,C),m.top=Ka((l.yMin-h.yMin)/R,0,g),m.bottom=Ka((h.yMax-l.yMax)/R,0,g)}else u.width*y<p-.5&&(m.left=u.width-1),u.height*f<x-.5&&(m.top=u.height-1);a.push({picture:u.name,pictureWidth:u.wholeWidth,pictureHeight:u.wholeHeight,x:u.x,y:u.y,width:u.width,height:u.height,rect:ja(Yo(o,h)),insets:m.left||m.top||m.right||m.bottom?m:null})}}art(e,t=new Set){let n=this.resolve(e);if(!n)return[];let r=new Set;for(let s of t){let o=s.includes("/")||s.startsWith("@")?this.resolve(`${e}/${s}`):null;o&&r.add(o.placement)}let a=[];return this.collect(n,Er,t,r,a),a}childPaths(e){let t=this.resolve(e);return t?(this.children.get(t.placement.charId)??[]).map(n=>n.name||`@${n.depth}`):[]}gauge(e){let t=this.resolve(e),n=t&&this.timelines.get(t.placement.charId);if(!t||!n||n.frames<2)return null;let r=this.grids.get(t.placement.charId)??null,a=(u,h,p)=>{let x=0;for(let y of Ja(n,u)){if(y.clipDepth>0){x=Math.max(x,y.clipDepth);continue}let f=[];this.collect({placement:y,world:Ji(t.world,y.matrix),grid:r},Er-1,new Set,new Set,f),(y.depth<=x?p:h).push(...f.map(m=>({depth:y.depth,art:m})))}},s=[],o=[],l=[];a(1,s,[]),a(n.frames,o,l);let c=(u,h)=>u.picture===h.picture&&u.x===h.x&&u.y===h.y&&["x","y","width","height"].every(p=>Math.abs(u.rect[p]-h.rect[p])<.5);if(l.push(...o.filter(({art:u})=>!s.some(h=>c(u,h.art)))),!l.length)return null;let d=Math.min(...l.map(u=>u.depth));return{back:s.filter(u=>u.depth<=d).map(u=>u.art),fill:l.map(u=>u.art),front:s.filter(u=>u.depth>d).map(u=>u.art)}}states(e,t){let n=new Map,r=this.resolve(e),a=r&&this.timelines.get(r.placement.charId);if(!r||!a)return n;let s=this.grids.get(r.placement.charId)??null;for(let o of t){let l=a.labels.get(o);if(l===void 0)continue;let c=[];for(let d of Ja(a,l))this.collect({placement:d,world:Ji(r.world,d.matrix),grid:s},Er-1,new Set,new Set,c);n.set(o,c)}return n}};var Dy=542327876,vr=128,tu=4096;function nu(i){let e=i>>11,t=i>>5&63,n=i&31;return[e<<3|e>>2,t<<2|t>>4,n<<3|n>>2]}var Iy=[255,65280,16711680,4278190080];function Py(i,e,t,n){let r=[92,96,100,104].map(o=>Iy.indexOf(e.getUint32(o,!0)));if(!(e.getUint32(84,!0)===0&&e.getUint32(88,!0)===32)||r.includes(-1)||i.length<vr+t*n*4)return null;let s=new Uint8ClampedArray(t*n*4);for(let o=0;o<s.length;o++)s[o]=i[vr+(o&-4)+r[o&3]];return{width:t,height:n,rgba:s}}function Fy(i){if(i.length<vr)return null;let e=new DataView(i.buffer,i.byteOffset,i.byteLength);if(e.getUint32(0,!0)!==Dy)return null;let t=e.getUint32(12,!0),n=e.getUint32(16,!0),r=["DXT1","DXT3","DXT5"].indexOf(String.fromCharCode(...i.subarray(84,88)));if(n<1||t<1||n>tu||t>tu)return null;if(r<0)return Py(i,e,n,t);let a=r===0?8:16,s=Math.ceil(n/4),o=Math.ceil(t/4);if(i.length<vr+s*o*a)return null;let l=new Uint8ClampedArray(n*t*4),c=new Uint8Array(16);for(let d=0;d<s*o;d++){let u=vr+d*a;if(c.fill(255),r===1){for(let A=0;A<16;A++)c[A]=(i[u+(A>>1)]>>(A&1)*4&15)*17;u+=8}else if(r===2){let A=i[u],w=i[u+1];for(let I=0;I<16;I++){let S=I*3,v=u+2+(S>>3),P=(i[v]|(S>>3<5?i[v+1]<<8:0))>>(S&7)&7;P===0?c[I]=A:P===1?c[I]=w:A>w?c[I]=((8-P)*A+(P-1)*w)/7:c[I]=P===6?0:P===7?255:((6-P)*A+(P-1)*w)/5}u+=8}let h=e.getUint16(u,!0),p=e.getUint16(u+2,!0),x=e.getUint32(u+4,!0),y=nu(h),f=nu(p),m=r===0&&h<=p,C=(A,w)=>y.map((I,S)=>(I*A+f[S]*w)/(A+w)),g=[y,f,C(m?1:2,1),m?[0,0,0]:C(1,2)],_=d%s*4,R=Math.floor(d/s)*4;for(let A=0;A<16;A++){let w=_+(A&3),I=R+(A>>2);if(w>=n||I>=t)continue;let S=x>>>A*2&3,v=(I*n+w)*4,P=g[S];l[v]=P[0],l[v+1]=P[1],l[v+2]=P[2],l[v+3]=m&&S===3?0:c[A]}}return{width:n,height:t,rgba:l}}function ts(i){let e=new Map;return t=>{let n=e.get(t);return n||(n=i(t),e.set(t,n),n.catch(()=>{e.delete(t)})),n}}async function iu(i,e){let t=await new Promise(n=>{i.toBlob(n)});if(!t)throw new Error(`${e}: no picture`);return URL.createObjectURL(t)}var ns=ts(async i=>{let e=await fetch(`/data/s9/Interface/GFx/${i}.ozd`);if(!e.ok)throw new Error(`${i}: ${e.status}`);let t=Fy(Ki(new Uint8Array(await e.arrayBuffer())));if(!t)throw new Error(`${i}: not a picture`);let n=document.createElement("canvas");return n.width=t.width,n.height=t.height,n.getContext("2d",{willReadFrequently:!0}).putImageData(new ImageData(t.rgba,t.width,t.height),0,0),n}),Ko=ts(async i=>iu(await ns(i),i)),ru=ts(async i=>{let e=await fetch(`/data/s9/Interface/GFx/${i}.ozg`);if(!e.ok)throw new Error(`${i}: ${e.status}`);return new es(Ki(new Uint8Array(await e.arrayBuffer())))}),Ny=ts(async i=>{let[e="",...t]=i.split("|"),[n=1,r=1,a=0,s=0,o=1,l=1]=t.map(Number),c=await ns(e),d=c.width/n,u=c.height/r;if(a===0&&s===0&&o===n&&l===r)return{url:await Ko(e),scaleX:d,scaleY:u};let h=document.createElement("canvas");return h.width=Math.max(1,Math.round(o*d)),h.height=Math.max(1,Math.round(l*u)),h.getContext("2d",{willReadFrequently:!0}).drawImage(c,a*d,s*u,o*d,l*u,0,0,h.width,h.height),{url:await iu(h,e),scaleX:d,scaleY:u}}),au=i=>Ny([i.picture,i.pictureWidth,i.pictureHeight,i.x,i.y,i.width,i.height].join("|"));var ky=768,lu=480/ky;function cu(i){let e=new Map,t=new Map;for(let n of i.split(/\r?\n/)){let r=n.trim();if(!r||r.startsWith(";"))continue;let a=/^\[(.+)\]$/.exec(r)?.[1];if(a!==void 0){t=e.get(a)??new Map,e.set(a,t);continue}let s=r.indexOf("=");s>0&&t.set(r.slice(0,s).trim(),r.slice(s+1).trim())}return e}var Mr=2;function Uy(i,e,t){let n=Math.max(0,i.box.height-2*Mr)/t;return{...i,multiline:!1,leading:0,fontHeight:i.fontHeight>0?Math.min(i.fontHeight,Math.floor(n/1.2)):0,box:{...i.box,y:i.box.y+n*e,height:n+2*Mr}}}function du(i,e){let t=i.get("S9Documents")?.get(`${e}.rml`)??"",n=/^([\w-]+):(\S+)\s+(\S+)(?:\s+(canvasdp))?/.exec(t);return n?{frame:n[1],root:n[2],element:n[3],canvasdp:!!n[4]}:null}function Oy(i,e,t){let n=du(i,e),r=n&&t.find(n.root);if(!n||!r?.hasSize)return null;let a={root:n.root,element:n.element,rect:r,anchors:[],missing:[]};for(let[s,o]of i.get(`S9Anchors ${e}.rml`)??[]){let[l="",c=""]=o.split("#"),d=t.findAnchor(n.root,l);if(!d){a.missing.push(s);continue}let u=d.hasSize&&l?t.textStyle(Vn(n.root,l.split("+")[0])):null,h=d;u&&l.includes("+")&&(u={...u,box:d});let p=/^(\d+)\/(\d+)$/.exec(c);u&&p&&(u=Uy(u,Number(p[1]),Number(p[2])),h=u.box),a.anchors.push({key:s,spec:l,rect:h,text:u})}return a}var _r=i=>Math.round(i*2)/2,Tt=i=>`${Number(i.toFixed(3))}px`;function su(i,e,t,n=1){Object.assign(i.style,{position:"absolute",left:Tt(_r((e.x-t.x)*n)),top:Tt(_r((e.y-t.y)*n)),right:"auto",bottom:"auto",margin:"0"}),e.hasSize&&Object.assign(i.style,{width:Tt(_r(e.width*n)),height:Tt(_r(e.height*n))})}function Wn(i,e){i.classList.add(e);let t=i.getAttribute("data-attr-class");t&&i.setAttribute("data-attr-class",`(${t}) + ' ${e}'`)}function Zi(i,e,t){if(t.startsWith("."))return e.querySelector(t);let[n="",...r]=t.split(" "),a=i.getElementById(n);return r.length?a?.querySelector(r.join(" "))??null:a}var Hy=(i,e)=>Math.abs(i.x-e.x)<.5&&Math.abs(i.y-e.y)<.5&&Math.abs(i.width-e.width)<.5&&Math.abs(i.height-e.height)<.5;async function ou(i,e=1){let t=await au(i);if(!i.insets)return`background: url("${t.url}") 0 0 / 100% 100% no-repeat; border-image: none;`;let{left:n,top:r,right:a,bottom:s}=i.insets,o=[r*t.scaleY,a*t.scaleX,s*t.scaleY,n*t.scaleX].map(l=>Number(l.toFixed(2))).join(" ");return`background: none; border: 0 solid transparent; border-image: url("${t.url}") ${o} fill / ${Tt(r*e)} ${Tt(a*e)} ${Tt(s*e)} ${Tt(n*e)} stretch;`}var Gy=["left","right","center","justify"];function zy(i,e,t){Wn(i,"s9-text");let{box:n}=t;Object.assign(i.style,{boxSizing:"border-box",paddingTop:Tt(Math.max(0,n.y-e.y)+Mr),paddingLeft:Tt(Math.max(0,n.x-e.x)+Mr+t.leftMargin),paddingRight:Tt(Math.max(0,e.x+e.width-n.x-n.width)+Mr+t.rightMargin),paddingBottom:"0",textAlign:Gy[t.align]??"left"}),t.fontHeight>0&&(i.style.fontSize=Tt(t.fontHeight),i.style.lineHeight=Tt(Math.round(t.fontHeight*1.15+t.leading))),t.multiline||(i.style.whiteSpace="nowrap",t.fontHeight>0&&(i.dataset.s9Fit=String(t.fontHeight)))}var Vy=`.s9-frame .option-label:empty { display: none; }
/* As wide in a frame's cell (26 of its units) as in the 20 of the other windows. */
.s9-frame .item-count-text { width: calc(24px * var(--root-scale, 1)); }
/* The vault's frame has four buttons in its row: without the last one the three stand in the middle, a little wider for their words. */
.s9w-storage:has(#btn_expand.hidden) :is(#btn_insert, #btn_take, #btn_lock) { width: 80px !important; }
.s9w-storage:has(#btn_expand.hidden) #btn_insert { left: 38.5px !important; }
.s9w-storage:has(#btn_expand.hidden) #btn_take { left: 123.5px !important; }
.s9w-storage:has(#btn_expand.hidden) #btn_lock { left: 208.5px !important; }
.s9w-party_info :is(#title, .party-name, .party-map, .party-coord, .party-hp-text, .party-empty-msg) { font-size: 11px !important; }
.s9w-friend_shell .actions .btn { font-size: 6.875px !important; padding: 0 1px !important; letter-spacing: -0.3px !important; }
.s9w-move_command #list_box { overflow-y: auto !important; overflow-x: hidden !important; }
.s9w-generic_confirm_dialog .s9-button:not(.hidden) { display: flex !important; align-items: center !important; justify-content: center !important; padding: 0 !important; }
.s9w-option_window .opt-nav { left: 22px !important; top: 82px !important; width: 284px !important; margin: 0 !important; display: flex !important; flex-direction: row !important; flex-wrap: wrap !important; justify-content: center !important; gap: 3px !important; }
.s9w-option_window .opt-nav-item { flex: 0 0 92px !important; width: 92px !important; height: 26px !important; line-height: 26px !important; margin: 0 !important; padding: 0 2px !important; border: 0 !important; box-sizing: border-box !important; font-size: 11px !important; letter-spacing: 0 !important; text-align: center !important; white-space: nowrap !important; text-transform: none !important; }
.s9w-option_window .opt-pane { top: 146px !important; height: 418px !important; }
.s9w-option_window .option-row-label { color: #d8d0c0 !important; font-size: 12px !important; flex: 1 !important; }
/* The frame's list has no text field to read a size from: the sockets' lines fill it. */
.s9w-mix_inventory #socket_list { font-size: 11px !important; line-height: normal !important; padding: 0 !important; }
.s9w-mix_inventory .socket-row { width: 100%; height: 15.8px; }
/* The stats' Vietnamese names are longer than the fields before their numbers: they start further left (cancel s9_frames.rcss's desktop translateX shift so Web doesn't shift twice). */
.s9w-character_info .exp-label, .s9w-character_info .exp-text { top: 117px !important; }
.s9w-character_info .exp-text { width: 243px !important; }
.s9w-character_info .point-probability-text { top: 130px !important; }
.s9w-character_info .point-text { top: 143px !important; height: 13px !important; }
.s9w-character_info .attr-label { left: 30px !important; width: 130px !important; }
.s9w-character_info .attr-label:lang(vi), .s9w-character_info.lang-vi .attr-label { left: 30px !important; width: 130px !important; transform: none !important; }
.s9w-character_info .level-label:lang(vi), .s9w-character_info.lang-vi .level-label { left: 24px !important; width: 39px !important; transform: none !important; }`;async function uu(i,e,t){let n=du(t,e);if(!n)throw new Error(`${e}: no frame`);let r=await ru(n.frame),a=Oy(t,e,r),s=i.getElementById(n.element);if(!a||!s)throw new Error(`${e}: nothing at ${n.frame}:${n.root}`);if(a.missing.length)throw new Error(`${e}: no place for ${a.missing.join(", ")}`);s.classList.add("s9-frame",`s9w-${e}`);for(let[C,g]of t.get(`S9Static ${e}.rml`)??[]){if(C==="*"){s.classList.add("s9-canvas-text");continue}for(let _ of g.split(/\s+/))Zi(i,s,C)?.removeAttribute(_)}let o=n.canvasdp?lu:1;Object.assign(s.style,{width:Tt(a.rect.width*o),height:Tt(a.rect.height*o)});let l=[],c=0,d=C=>{let g=`s9art-${c++}`;return l.push(ou(C,o).then(_=>`.s9-frame .${g} { ${_} }`)),g},u=(C,g,_)=>{let R=i.createElement("div");return R.className=`s9-art ${_} ${d(C)}`,su(R,C.rect,g,o),R},h=t.get("S9CssOwned")?.get(`${e}.rml`),p=h!==void 0?new Set(h.split(/\s+/).filter(Boolean)):null,x=new Set((t.get("S9Hidden")?.get(`${e}.rml`)??"").split(/\s+/).filter(Boolean)),y=new Map,f=[];for(let{key:C,spec:g,rect:_,text:R}of a.anchors){if(p&&!p.has(C)){if(!g.includes("+")){let $=g.slice(g.lastIndexOf("/")+1);$&&!$.startsWith("@")&&x.add($)}continue}let A=Zi(i,s,C);if(!A)throw new Error(`${e}: no element ${C}`);y.set(A,_),R&&zy(A,_,R);let w=g.slice(g.lastIndexOf("/")+1);if(g.includes("+")||!w||w.startsWith("@")||!_.hasSize)continue;let I=r.states(Vn(n.root,g),["up","over","down","selected_up","selected_over","selected_down"]),S=I.get("up");if(!S?.length||I.size<2)continue;let v=I.get("over")??S,P=new Map([["up",S],["over",v],["down",I.get("down")??v]]),G=I.get("selected_up");if(G?.length){let $=I.get("selected_over")??G;P.set("selected_up",G).set("selected_over",$).set("selected_down",I.get("selected_down")??$)}f.push({target:A,rect:_,states:P}),x.add(w)}for(let[C,g]of t.get(`S9Gauges ${e}.rml`)??[]){let[_="",R,...A]=g.split(/\s+/),w=Zi(i,s,C),I=w?.parentElement,S=Vn(n.root,_),v=r.find(S),P=r.gauge(S);if(!w||!I||!v?.hasSize||!P)throw new Error(`${e}: no gauge ${C}`);let G=($,L)=>{let N=u($,v,L);return R!=="right"&&Object.assign(N.style,{top:"auto",bottom:Tt(_r(v.y+v.height-$.rect.y-$.rect.height))}),N};Wn(w,"s9-gauge"),Wn(w,R==="right"?"s9-gauge-horizontal":"s9-gauge-vertical"),I.prepend(...P.back.map($=>u($,v,""))),w.after(...P.front.map($=>u($,v,""))),w.prepend(...P.fill.map($=>G($,"s9-gauge-main")));for(let $ of A){let[L="",N=""]=$.split("="),V=r.gauge(Vn(n.root,N));if(!V)throw new Error(`${e}: no gauge ${$}`);w.prepend(...V.fill.map(Y=>G(Y,`s9-gauge-alt-${L}`))),l.push(Promise.resolve(`.s9-frame .s9-gauge .s9-gauge-alt-${L}, .s9-frame .s9-gauge.${L} .s9-gauge-main { display: none; }
.s9-frame .s9-gauge.${L} .s9-gauge-alt-${L} { display: block; }`))}x.add(_.slice(_.lastIndexOf("/")+1))}for(let[C,g]of t.get(`S9Art ${e}.rml`)??[]){if(p&&!p.has(C))continue;let _=Zi(i,s,C),R=_&&y.get(_);if(!_||!R)throw new Error(`${e}: no place for the art of ${C}`);let A=g.split("+");_.append(...A.flatMap(w=>r.art(Vn(n.root,w),x)).map(w=>u(w,R,"s9-part")));for(let w of A)x.add(w)}let m=t.get(`S9Front ${e}.rml`)??new Map;for(let[C,g]of m){let[_="",R=""]=g.split(/\s+/),A=Zi(i,s,_);if(A?.parentElement!==s)throw new Error(`${e}: no place in front of ${_}`);let w=C.replace(/\+$/,""),I=r.childPaths(n.root),S=C===w?[w]:I.slice(I.indexOf(w)).filter(G=>!x.has(G)&&(G===w||!m.has(G))),v=S.flatMap(G=>r.art(Vn(n.root,G),x)).map(G=>u(G,a.rect,"s9-front"));for(let G of v)G.style.zIndex=R;let P=A;for(;P.nextElementSibling?.classList.contains("s9-front");)P=P.nextElementSibling;P.after(...v);for(let G of S)x.add(G)}s.prepend(...r.art(n.root,x).map(C=>u(C,a.rect,"")));for(let[C,g]of y){let _=a.rect;for(let R=C.parentElement;R&&R!==s;R=R.parentElement){let A=y.get(R);if(A){_=A;break}}su(C,g,_,o),Wn(C,"s9-anchored")}f.forEach(({target:C,rect:g,states:_},R)=>{if(Wn(C,"s9-button"),_.has("selected_up")&&Wn(C,"s9-toggle"),[..._.values()].every(w=>w.length===1&&Hy(w[0].rect,g))){Wn(C,`s9btn-${R}`);let w=`.s9-frame ${C.id?`#${C.id}`:""}.s9-button.s9btn-${R}`,I=`#${n.element}.s9-frame .s9-like-${C.id}`;for(let[S,v]of[["up",""],["over",":hover"],["down",":active"],["selected_up",".on"],["selected_over",".on:hover"],["selected_down",".on:active"]]){let P=_.get(S)?.[0];P&&l.push(ou(P,o).then(G=>`${w}${v}, ${I}${v} { ${G} }`))}return}C.prepend(...[..._].flatMap(([w,I])=>I.map(S=>u(S,g,`s9-state s9-state-${w}`))))});for(let C of t.get(`S9Captions ${e}.rml`)?.keys()??[]){let g=Zi(i,s,C);if(!g)continue;Wn(g,"s9-caption");let _=i.createElement("span");_.className="s9-caption-words",g.append(_)}return e==="option_window"&&l.push(Promise.all(["btn_s01","btn_s02","btn_s03","btn_select_1"].map(Ko)).then(([C,g,_,R])=>[`.s9w-option_window .opt-nav-item { color: #d8c8a0 !important; background: url("${C}") 0 0 / 100% 100% no-repeat !important; }`,`.s9w-option_window .opt-nav-item:hover { color: #ffffff !important; background: url("${g}") 0 0 / 100% 100% no-repeat !important; }`,`.s9w-option_window .opt-nav-item:active { color: #ffffff !important; background: url("${_}") 0 0 / 100% 100% no-repeat !important; }`,`.s9w-option_window .opt-nav-item.active-tab { color: #ffffff !important; background: url("${R}") 0 0 / 100% 100% no-repeat !important; }`].join(`
`))),{width:a.rect.width*o,height:a.rect.height*o,top:(a.rect.y-r.canvas.y)*o,...n.canvasdp?{canvasDp:!0}:{},css:[Vy,...await Promise.all(l)].join(`
`)}}function hu(i,e,t){return i.replace(/\/\*[\s\S]*?\*\//g,"").replace(/([^{}]+)\{([^{}]*)\}/g,(n,r,a)=>{let s=r.split(",").filter(o=>{let l=/\.s9w-([\w-]+)/.exec(o)?.[1];return(!l||l===e)&&(t||!o.includes(".s9-canvas-text"))});return s.length?`${s.join(",")}{${a}}`:""})}var mi="/data/Interface/RmlUi",qy={classic:"legacy",legacy:null,modern:null,s9:"modern"};var Tn="legacy",wr=new Map,Zo="s9tex://",pi=new Map,ui=new Map,is=new Map,Xy=3e4,Qo=0,el=Gd(),ss=new Map;function tl(i){Qo++,el.failed(i)}async function Su(i,e=Xy){let t=new AbortController,n=setTimeout(()=>t.abort(new Error(`Timed out fetching ${i}`)),e);try{return await fetch(i,{signal:t.signal})}finally{clearTimeout(n)}}async function Ar(i){if(!wr.has(i)){let e;e=(async()=>{try{let t=await Su(i);if(t.status===404)return null;if(!t.ok)throw new Error(`HTTP ${t.status} fetching ${i}`);return await t.text()}catch(t){throw wr.get(i)===e&&wr.delete(i),t}})(),wr.set(i,e)}return wr.get(i)}function nl(i=Tn){let e=[];for(let t=i;t;t=qy[t])e.push(t);return e}async function Cu(i,e=Tn){for(let r of nl(e)){let a=`${mi}/themes/${r}/${i}.rml`,s=await Ar(a);if(s)return{url:a,text:s}}let t=`${mi}/${i}.rml`,n=await Ar(t);if(!n)throw new Error(`Interface document ${i}.rml not found`);return{url:t,text:n}}async function pu(i,e,t=Tn){let n=new URL(i,`http://x${e}`).pathname,r=i.split("/").pop(),a=nl(t).map(o=>`${mi}/themes/${o}/${r}`),s=i.startsWith("themes/")?[n]:n===`${mi}/${r}`?[...a,n]:[...new Set([n,...a,`${mi}/${r}`])];for(let o of s){let l=await Ar(o);if(l)return{url:o,text:l}}return null}async function $y(i=Tn){let e=is.get(i);if(!e){let t;t=(async()=>{try{let n={};for(let r of nl(i).reverse()){let a=await Ar(`${mi}/themes/${r}/tokens.ini`);for(let s of(a??"").split(/\r?\n/)){let o=s.match(/^\s*([\w-]+)\s*=\s*(.*?)\s*$/);o&&!s.trim().startsWith(";")&&(n[o[1]]=o[2])}}return n}catch(n){throw is.get(i)===t&&is.delete(i),n}})(),e=t,is.set(i,e)}return e}function as(i){return i.getContext("2d",{willReadFrequently:!0})}function Yy(i){return i.length>=12&&i[0]===137&&i[1]===80&&i[2]===78&&i[3]===71&&i[4]===137&&i[5]===80&&i[6]===78&&i[7]===71&&i[8]===13&&i[9]===10&&i[10]===26&&i[11]===10?i.subarray(4):i.length>=8&&i[0]===137&&i[1]===80&&i[2]===78&&i[3]===71&&i[4]===13&&i[5]===10&&i[6]===26&&i[7]===10?i:null}async function Eu(i){if(!pi.has(i)){let e;e=(async()=>{let t;ss.set(i,new Promise(n=>{t=n}));try{if(i.startsWith(Zo))return await ns(i.slice(Zo.length).replace(/\.\w+$/,""));let n=await Od(async()=>{let s=await Su(i);if(s.status===404)return null;if(!s.ok)throw new Error(`HTTP ${s.status} fetching ${i}`);return new Uint8Array(await s.arrayBuffer())},{onFailure:t});if(!n)return el.loaded(i),null;let r=document.createElement("canvas"),a=Yy(n);if(a){let s=await createImageBitmap(new Blob([new Uint8Array(a)],{type:"image/png"}));r.width=s.width,r.height=s.height,as(r).drawImage(s,0,0)}else if(n[0]===255&&n[1]===216){let s=await createImageBitmap(new Blob([n],{type:"image/jpeg"}));r.width=s.width,r.height=s.height,as(r).drawImage(s,0,0)}else{let{width:s,height:o,pixels:l}=Xa(n);r.width=s,r.height=o,as(r).putImageData(new ImageData(new Uint8ClampedArray(l.buffer,l.byteOffset,l.length),s,o),0,0)}return el.loaded(i),r}catch(n){return pi.get(i)===e&&pi.delete(i),tl(i),console.warn("Interface image",i,n),null}finally{ss.delete(i)}})(),pi.set(i,e)}return pi.get(i)}var hi=new Map;async function jy(i,e){if(!hi.has(i)){let n;n=(async()=>{let r=await Eu(i);if(!r)return!pi.has(i)&&hi.get(i)===n&&hi.delete(i),null;let a=await new Promise(s=>r.toBlob(s,"image/png"));return a?{url:URL.createObjectURL(a),width:r.width,height:r.height}:(tl(i),hi.get(i)===n&&hi.delete(i),null)})(),hi.set(i,n)}let t=hi.get(i);return e?e.wait(t,ss.get(i)):t}function Ky(i,e,t=!1){let[n,r,a,s]=e??[0,0,i.width,i.height];if(t&&n===0&&r===0&&a===i.width&&s===i.height)return`background: url("${i.url}") 0 0 repeat;`;let o=i.width/a*100,l=i.height/s*100,c=i.width===a?0:n/(i.width-a)*100,d=i.height===s?0:r/(i.height-s)*100;return`background: url("${i.url}") ${c.toFixed(4)}% ${d.toFixed(4)}% / ${o.toFixed(4)}% ${l.toFixed(4)}% no-repeat;`}async function il(i,e,t){let n=`${i}#${e?e.join(","):""}`;if(!ui.has(n)){let a;a=(async()=>{let s=i?await Eu(i):null;if(!s)return i&&!pi.has(i)&&ui.get(n)===a&&ui.delete(n),null;let[o,l,c,d]=e??[0,0,s.width,s.height],u=document.createElement("canvas");u.width=Math.max(1,Math.round(c)),u.height=Math.max(1,Math.round(d)),as(u).drawImage(s,o,l,c,d,0,0,c,d);let h=await new Promise(p=>u.toBlob(p,"image/png"));return h?URL.createObjectURL(h):(i&&tl(i),ui.get(n)===a&&ui.delete(n),null)})(),ui.set(n,a)}let r=ui.get(n);return t?t.wait(r,ss.get(i??"")):r}var Jy=/^\.\.\/.*\.(tga|jpe?g)$/i;var vu=i=>Number(String(i).replace(/px|dp/,""));function Zy(i,e){let t=new Map,n=i.replace(/@spritesheet\s+[\w-]+\s*\{([^}]*)\}/g,(r,a)=>{let s=null,o=1,l=[];for(let c of a.split(";")){let[d,...u]=c.split(":");if(!d?.trim()||!u.length)continue;let h=u.join(":").trim();d.trim()==="src"?s=new URL(h.replace(/["']/g,""),`http://x${e}`).pathname:d.trim()==="resolution"?o=Yd(h):l.push([d.trim(),h.split(/\s+/).slice(0,4).map(vu)])}for(let[c,d]of l)t.set(c,{src:s,rect:d,resolution:o});return""});return{sprites:t,rest:n}}function Qy(i,e,t){let n=i.get(e);return!n&&e.startsWith(Zo)?e:n?n.src??"":new URL(e,`http://x${t}`).pathname}async function mu(i){let e=i.trim().split(/\s+/),t=e[0].replace(/["']/g,""),n=this.sprites.get(t),r=Qy(this.sprites,t,this.sheetUrl),a=e.find(o=>o==="repeat-x"||o==="repeat-y"||o==="no-repeat");if(e.includes("cover")||a){let o=await il(r||null,n?.rect??null,this.limit);if(!o)return"background: none;";if(a)return`background: url("${o}") ${e.slice(e.indexOf(a)+1).join(" ")||"left top"} ${a};`;let l=e.slice(e.indexOf("cover")+1).filter(c=>c!=="flip-horizontal").join(" ")||"center center";return`background: url("${o}") ${l} / cover no-repeat;`}let s=await jy(r,this.limit);return s?Ky(s,n?.rect,e.includes("tile")):"background: none;"}async function eb(i,e,t){let[n,r]=i.split(",").map(I=>I.trim()),a=e.get(n),s=e.get(r);if(!a)return"";let o=await il(a.src,a.rect,t);if(!s)return`background: ${At(o)} 0 0 / 100% 100% no-repeat;`;let[l,c,d,u]=a.rect,[h,p,x,y]=s.rect,f=p-c,m=h-l,C=l+d-(h+x),g=c+u-(p+y),[_,R,A,w]=jd(f,C,g,m,a.resolution??1);return`box-sizing: border-box; border-style: solid; border-color: transparent; border-image: ${At(o)} ${f} ${C} ${g} ${m} fill stretch; border-width: ${_}px ${R}px ${A}px ${w}px;`}async function fu(i,e,t,n){let r=e.split(",").map(o=>o.trim().split(/\s+/)[0]),a=await Promise.all(r.map(o=>{let l=t.get(o);return l?il(l.src,l.rect,n):null})),s=r.map(o=>t.get(o)?.rect??[0,0,0,0]);if(i==="tiled-horizontal"&&a.length>=3)return $d(a,s[0][2],s[2][2]);if(i==="tiled-box"&&a.length>=9){let[o,l,c,d,u,h,p,x,y]=a,[,,f,m]=s[0],[,,C,g]=s[8];return`background: ${At(o)} left top no-repeat, ${At(c)} right top no-repeat, ${At(p)} left bottom no-repeat, ${At(y)} right bottom no-repeat, ${At(l)} ${f}px top / calc(100% - ${f+C}px) ${m}px no-repeat, ${At(x)} ${f}px bottom / calc(100% - ${f+C}px) ${g}px no-repeat, ${At(d)} left ${m}px / ${f}px calc(100% - ${m+g}px) no-repeat, ${At(h)} right ${m}px / ${C}px calc(100% - ${m+g}px) no-repeat, ${At(u)} ${f}px ${m}px / calc(100% - ${f+C}px) calc(100% - ${m+g}px) no-repeat;`}return a[0]?`background: ${At(a[0])} 0 0 / 100% 100% no-repeat;`:""}async function xu(i,e,t){let n=[];i.replace(e,(s,...o)=>(n.push(t(s,...o)),""));let r=await Promise.all(n),a=0;return i.replace(e,()=>r[a++])}function tb(i,e){let t=vu(i)||1;return`text-shadow: ${[[-t,0],[t,0],[0,-t],[0,t],[-t,-t],[t,t],[-t,t],[t,-t]].map(([n,r])=>`${n}px ${r}px 0 ${e}`).join(", ")};`}var gu=new Map;function nb(i){let e=/\b(none|hidden|dotted|dashed|solid|double|groove|ridge|inset|outset)\b/i,t=/border-width\s*:\s*(?!0(?:px)?\s*;)/i;return i.replace(/\b(border(?:-(?:top|right|bottom|left))?)\s*:\s*([^;{}]+);/gi,(n,r,a)=>{let s=a.trim();if(e.test(s))return n;let o=/^(\d+(?:\.\d+)?(?:px|em|rem|dp))\s+(.+)$/i.exec(s);return o?`${r}: ${o[1]} solid ${o[2]};`:n}).replace(/\{([^{}]+)\}/g,(n,r)=>/border-style\s*:/i.test(r)?n:t.test(r)&&/border-color\s*:/i.test(r)?`{${r} border-style: solid; }`:n)}async function Jo(i,e,t=new Map,n,r=Tn){let a=await $y(r),s=i.replace(/\/\*[\s\S]*?\*\//g,""),o=Zy(s,e);for(let[l,c]of o.sprites)t.set(l,c),(r===Tn||!gu.has(l))&&gu.set(l,c);return s=o.rest.replace(/token\(([\w-]+)\)/g,(l,c)=>a[c]??"inherit").replace(/(\d)dp\b/g,"$1px"),s=Wd(Vd(s)).replace(/rgba\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+(?:\.\d+)?)\s*\)/g,(l,c,d,u,h)=>h.includes(".")?l:`rgba(${c}, ${d}, ${u}, ${(Number(h)/255).toFixed(3)})`).replace(/font-effect:\s*outline\(\s*([\d.]+px)\s+([^)]+)\)\s*;/g,(l,c,d)=>tb(c,d.trim())).replace(/font-effect:\s*shadow\(\s*([\d.-]+px)\s+([\d.-]+px)\s+([^)]+)\)\s*;/g,(l,c,d,u)=>`text-shadow: ${c} ${d} 0 ${u.trim()};`).replace(/font-effect:[^;]*;/g,"").replace(/image-color:\s*([^;]+);/g,(l,c)=>Kd(c)).replace(/tab-index:[^;]*;/g,"").replace(/drag:[^;]*;/g,"").replace(/nav[\w-]*:[^;]*;/g,""),s=await xu(s,/decorator:\s*([\w-]+)\(([^;()]*)\)\s*;/g,async(l,c,d)=>{if(c==="image"||c==="additive-image"){let u=await mu.call({sprites:t,sheetUrl:e,limit:n},d);return c==="additive-image"?`${u} mix-blend-mode: screen;`:u}return c==="ninepatch"?eb(d,t,n):fu(c,d,t,n)}),s=await xu(s,/decorator:\s*([\w-]+\([^;]*)\s*;/g,async(l,c)=>{let u=(await Promise.all(qd(c).map(async({kind:h,args:p,area:x})=>{let y=h==="image"?await mu.call({sprites:t,sheetUrl:e,limit:n},p.replace("scale-none","no-repeat")):await fu(h,p,t,n);return/^background: (?!none;)/.test(y)?Xd(y,x):""}))).filter(Boolean).join(", ");return u?`background: ${u};`:""}),nb(s.replace(/decorator:\s*none\s*;/g,"background-image: none;"))}var ib=`
:host { all: initial; position: absolute; left: 0; top: 0; width: 0; height: 0; }
.rml-body { position: absolute; left: 0; top: 0; color: #fff; font-family: ${kd}, sans-serif; font-size: calc(12px * var(--hnmo-text-scale, 1)); line-height: 1.2; text-rendering: ${Ud}; }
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
    max-height: calc((100dvh - 20px) / var(--root-scale, 1));
    overflow-x: hidden;
    overflow-y: auto;
  }
}
.rml-body.hnmo-modern-hud:not(.stage):not(.hud-board) #panel {
  max-width: calc((100vw - 16px) / var(--root-scale, 1));
  max-height: calc((100vh - 20px) / var(--root-scale, 1));
  max-height: calc((100dvh - 20px) / var(--root-scale, 1));
  overflow-x: hidden;
  overflow-y: auto;
}
@media (max-width: 820px), (max-height: 520px) {
  .rml-body :is(button, [role="button"], [data-event-click], .btn, .tab, .tab-btn, input[type="checkbox"], select) {
    touch-action: manipulation;
  }
  /* Only expand touch area on isolated close buttons with no neighbours within reach. */
  .rml-body :is(#frame_corner_close, .opt-close):not(.no-touch-expand)::after {
    content: "";
    position: absolute;
    left: 50%;
    top: 50%;
    transform: translate(-50%, -50%);
    min-width: calc(44px / var(--panel-scale, var(--root-scale, 1)));
    min-height: calc(44px / var(--panel-scale, var(--root-scale, 1)));
    width: 100%;
    height: 100%;
    pointer-events: auto;
  }
  :host(.rml-friend_shell) #panel:not(.s9-frame) #tabs .btn {
    width: 21% !important;
    margin-right: 1% !important;
    padding: 0 2px !important;
    font-size: 6.5px !important;
    overflow: hidden !important;
    text-overflow: ellipsis !important;
    white-space: nowrap !important;
  }
  :host(.rml-friend_shell) #panel:not(.s9-frame) #reject {
    max-width: 32% !important;
    font-size: 8.5px !important;
    overflow: hidden !important;
    text-overflow: ellipsis !important;
    white-space: nowrap !important;
  }
  :host(.rml-friend_shell) #panel:not(.s9-frame) .actions .btn {
    font-size: 7px !important;
    padding: 0 1px !important;
    overflow: hidden !important;
    text-overflow: ellipsis !important;
    white-space: nowrap !important;
  }
  :host(.rml-mix_inventory) .mix-unwrapped {
    width: calc(156px * var(--root-scale, 1));
    white-space: normal;
    overflow-wrap: break-word;
    overflow: hidden;
  }
  :host(.rml-gens_ranking) #panel:not(.s9-frame) #gr_level_label {
    left: 13px !important;
    width: calc(74px * var(--root-scale, 1)) !important;
    text-align: left !important;
  }
  :host(.rml-gens_ranking) #panel:not(.s9-frame) #gr_title_name {
    left: 90px !important;
    width: calc(86px * var(--root-scale, 1)) !important;
    text-align: right !important;
  }
  :host(.rml-gens_ranking) #gr_rank_label,
  :host(.rml-gens_ranking) #gr_contrib_label {
    width: calc(108px * var(--root-scale, 1));
  }
  :host(.rml-gens_ranking) #gr_desc_label {
    width: calc(150px * var(--root-scale, 1));
    text-align: left;
  }
  :host(.rml-gens_ranking) .gr-desc.scroll-pane {
    height: calc(114px * var(--root-scale, 1)) !important;
    overflow-y: auto !important;
  }
  :host(.rml-my_shop) #panel:not(.s9-frame) .shop-notice,
  :host(.rml-purchase_shop) #panel:not(.s9-frame) .shop-notice {
    height: calc(126px * var(--root-scale, 1)) !important;
    line-height: 1.28;
    overflow-y: auto;
  }
  :host(.rml-option_window) .option-tab-row {
    top: 10px !important;
    height: 26px !important;
    align-items: stretch !important;
  }
  :host(.rml-option_window) .option-tab-btn {
    display: inline-flex !important;
    align-items: center !important;
    justify-content: center !important;
    box-sizing: border-box !important;
    height: 26px !important;
    line-height: 1.2 !important;
    padding: 0 4px !important;
    margin: 0 !important;
  }
  :host(.rml-option_window) .option-tab-scroll {
    top: 42px !important;
  }
}
/* A root the web scales as a whole (the 640x480 board stretched to the window, --board-scale): a
   .stage / .hud-board inside counter-scales its text by the whole scale, as on the desktop. */
.rml-body .stage { --root-scale: calc(var(--ui-scale, 1) * var(--board-scale, 1)); }
.rml-body .hud-board { --root-scale: calc(var(--hud-scale, 1) * var(--board-scale, 1)); }
`;async function rb(i,e,t=Tn){let n=await Cu(e,t),r=new DOMParser().parseFromString(n.text.replace(/&nbsp;/g,"&#160;").replace(/<\/?template\b[^>]*>/g,""),"text/html"),a=/<template\b[^>]*\bcontent="([^"]+)"/.exec(n.text)?.[1]??"content",s=r.getElementById(a);if(s){for(let o of[...i.body.childNodes])s.append(r.importNode(o,!0));for(let o of[...r.head.querySelectorAll("link")].reverse())o.setAttribute("href",new URL(o.getAttribute("href")??"",`http://x${n.url}`).pathname),i.head.prepend(i.importNode(o,!0));i.body.removeAttribute("template");for(let o of[...r.body.attributes])o.name==="class"?i.body.className=`${o.value} ${i.body.className}`.trim():i.body.hasAttribute(o.name)||i.body.setAttribute(o.name,o.value);i.body.replaceChildren(...[...r.body.childNodes].map(o=>i.importNode(o,!0)))}}var o1=zd(ab,{keep:i=>i.complete});var yu="s9:",rl="s9",bu="classic:";async function ab(i){if(i.startsWith(bu))return rs(i.slice(bu.length),"classic");if(!i.startsWith(yu))return rs(i,Tn);let e=i.slice(yu.length);try{return await rs(e,rl)}catch(t){return console.warn("Interface",t),{...await rs(e,Tn),complete:!1}}}async function sb(){let i=await Ar(`${mi}/themes/${rl}/theme.ini`);if(!i)throw new Error("no Season 9 theme");return cu(i)}async function rs(i,e){let t=Qo,n=Hd(),{url:r,text:a}=await Cu(i,e),s=new DOMParser().parseFromString(a.replace(/&nbsp;/g,"&#160;"),"text/html"),o=s.body.getAttribute("template");o&&await rb(s,o,e);let l=e===rl?await uu(s,i,await sb()):null;for(let x of s.querySelectorAll(".sharp-text > .text-fit.fit-line:only-child"))x.replaceWith(...x.childNodes);for(let x of s.querySelectorAll("img[src]")){let y=x.getAttribute("src")??"";Jy.test(y)&&(x.setAttribute("data-rml-src",y),x.removeAttribute("src"))}let c=[...s.querySelectorAll('link[type="text/rcss"], link[href$=".rcss"]')].map(x=>x.getAttribute("href")??""),d=new Map,u=await Promise.all(c.map(x=>pu(x,r,e))),h=[];for(let x of u)x&&h.push(await Jo(x.text,x.url,d,n,e));for(let x of s.querySelectorAll("style"))h.push(await Jo(x.textContent??"",r,d,n,e)),x.remove();if(l){let x=!!s.querySelector(".s9-canvas-text");for(let y of["s9_frames.rcss","s9_windows.rcss"]){let f=await pu(y,r,e);if(!f)throw new Error(`${y} not found`);h.push(await Jo(hu(f.text,i,x),f.url,d,n,e))}h.push(l.css)}let p=ib+h.join(`
`).replace(/(^|[\s,}])body(?=[\s,{.#:[])/g,"$1.rml-body");return{xml:s,css:p,complete:!n.gaveUp()&&Qo===t,seasonNine:l&&{width:l.width,height:l.height,top:l.top,...l.canvasDp?{canvasDp:!0}:{}}}}var lb="hnmo.chat.blocked",cb="hnmo.chat.filter";function Mu(i,e){try{let t=localStorage.getItem(i);return t===null?e:JSON.parse(t)}catch{return e}}var M1=new Set(Mu(lb,[]).map(i=>i.toLowerCase()));var db=["fuck","fucking","fucker","shit","bitch","cunt","dick","pussy","asshole","bastard","motherfucker","nigger","retard","whore","slut","\u0111\u1ECBt","\u0111\u1EE5","\u0111\xE9o","c\u1EB7c","l\u1ED3n","bu\u1ED3i","\u0111\u0129","\xF3c ch\xF3","m\u1EB9 m\xE0y","con m\u1EB9 m\xE0y","th\u1EB1ng ch\xF3","ch\xF3 ch\u1EBFt","s\xFAc v\u1EADt","\u0111m","\u0111mm","dmm","\u0111cm","dcm","\u0111cmm","dcmm","vcl","vkl","clm","cmm","\u0111km","dkm"],ub=i=>i.replace(/[.*+?^${}()|[\]\\]/g,"\\$&"),hb=[...db].sort((i,e)=>e.length-i.length),_u="A-Za-z0-9\xC0-\u1EF9\u0111\u0110",w1=new RegExp(`(^|[^${_u}])(${hb.map(ub).join("|")})(?=$|[^${_u}])`,"giu"),A1=Mu(cb,!0);var D1=new TextDecoder("utf-8"),I1=new TextEncoder;var xi=8,sl=4,fi=256,wu=64,Tr=xi*sl;function pb(i){let e=["TileGrass01","TileGrass02","TileGround01","TileGround02","TileGround03","TileWater01","TileWood01","TileRock01","TileRock02","TileRock03","TileRock04","TileRock05","TileRock06","TileRock07"];for(let t=1;t<=16;t++)e.push(`ExtTile${String(t).padStart(2,"0")}`);return e.map(t=>`${i}/${t}.jpg`)}async function Au(i){try{let e=await mn(`/data/${i}`);return await createImageBitmap(new Blob([e],{type:"image/jpeg"}))}catch{return null}}async function mb(i,e){let t=document.createElement("canvas");t.width=xi*fi,t.height=sl*fi;let n=t.getContext("2d");n.fillStyle="#555",n.fillRect(0,0,t.width,t.height);let r=new Float32Array(Tr).fill(wu/fi);(await Promise.all(i.slice(0,Tr).map((o,l)=>e.has(l)?Au(o):null))).forEach((o,l)=>{if(!o)return;let c=l%xi*fi,d=Math.floor(l/xi)*fi;n.drawImage(o,c,d,fi,fi),r[l]=wu/o.width});let s=new Ta(t);return s.flipY=!1,s.generateMipmaps=!1,s.minFilter=gt,{texture:s,scales:r}}async function Tu(i){let e=await Au(i),t=new Float32Array(le*le*3).fill(1);if(!e)return t;let n=document.createElement("canvas");n.width=n.height=le;let r=n.getContext("2d",{willReadFrequently:!0});r.drawImage(e,0,0,le,le);let{data:a}=r.getImageData(0,0,le,le);for(let s=0;s<le*le;s++)t[s*3]=a[s*4]/255,t[s*3+1]=a[s*4+1]/255,t[s*3+2]=a[s*4+2]/255;return t}function al(i,e){let t=new wn(i,le,le,Bo,Jt);return t.magFilter=t.minFilter=e?gt:lt,t.needsUpdate=!0,t}function fb(i){let e=new Uint8Array(le*le*4);for(let n=0;n<le*le;n++)e[n*4]=i[n*3]*255,e[n*4+1]=i[n*3+1]*255,e[n*4+2]=i[n*3+2]*255,e[n*4+3]=255;let t=new wn(e,le,le,yt);return t.magFilter=t.minFilter=gt,t.needsUpdate=!0,t}function xb(i){let e=le*le,t=new Float32Array(e*3),n=new Float32Array(e*2);for(let o=0;o<le;o++)for(let l=0;l<le;l++){let c=o*le+l;t.set([l*Be,o*Be,i[c]],c*3),n.set([l,o],c*2)}let r=new Uint32Array((le-1)*(le-1)*6),a=0;for(let o=0;o<le-1;o++)for(let l=0;l<le-1;l++){let c=o*le+l,d=c+1,u=c+le,h=u+1;r.set([c,d,h,c,h,u],a),a+=6}let s=new wt;return s.setAttribute("position",new rt(t,3)),s.setAttribute("cell",new rt(n,2)),s.setIndex(new rt(r,1)),s.computeBoundingSphere(),s}var Rr=32;var gb=`
  attribute vec2 cell;
  varying vec2 vCell;
  varying float vDepth;
  void main() {
    vCell = cell;
    vec4 viewPosition = modelViewMatrix * vec4(position, 1.0);
    vDepth = -viewPosition.z;
    gl_Position = projectionMatrix * viewPosition;
  }
`,yb=`
  uniform sampler2D atlas;
  uniform sampler2D layer1Map;
  uniform sampler2D layer2Map;
  uniform sampler2D alphaMap;
  uniform sampler2D lightMap;
  uniform float tileScale[${Tr}];
  uniform vec3 dynamicLightAt[${Rr}];
  uniform vec3 dynamicLightColor[${Rr}];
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
    vec2 slot = vec2(mod(index, ${xi}.0), floor(index / ${xi}.0));
    vec2 uv = (slot + 0.004 + local * 0.992) / vec2(${xi}.0, ${sl}.0);
    return texture2D(atlas, uv).rgb;
  }

  void main() {
    vec2 cellUv = (floor(vCell) + 0.5) / ${le}.0;
    vec2 vertexUv = (vCell + 0.5) / ${le}.0;
    float layer1 = floor(texture2D(layer1Map, cellUv).r * 255.0 + 0.5);
    float layer2 = floor(texture2D(layer2Map, cellUv).r * 255.0 + 0.5);
    vec3 color = tileColor(min(layer1, ${Tr-1}.0), vCell);
    float cover = layer1 == holeTile ? 0.0 : 1.0;
    if (layer2 < ${Wo}.0) {
      float alpha = texture2D(alphaMap, vertexUv).r;
      color = mix(color, tileColor(min(layer2, ${Tr-1}.0), vCell), alpha);
      cover = mix(cover, layer2 == holeTile ? 0.0 : 1.0, alpha);
    }
    if (cover < 0.5) discard;
    vec3 light = texture2D(lightMap, vertexUv).rgb;
    // AddTerrainLight: the effects' lights, (range - distance) / range of their colour, in cells.
    for (int i = 0; i < ${Rr}; i++) {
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
`;function bb(i){let e=new Set(i.layer1);for(let t of i.layer2)t!==Wo&&e.add(t);return e}async function Ru({worldDir:i,heights:e,mapping:t,light:n,fog:r,holeTile:a=-1}){let{texture:s,scales:o}=await mb(pb(i),bb(t)),l=new ln({vertexShader:gb,fragmentShader:yb,uniforms:{atlas:{value:s},layer1Map:{value:al(t.layer1,!1)},layer2Map:{value:al(t.layer2,!1)},alphaMap:{value:al(t.alpha,!0)},lightMap:{value:fb(n)},tileScale:{value:Array.from(o)},dynamicLightAt:{value:Array.from({length:Rr},()=>new D)},dynamicLightColor:{value:Array.from({length:Rr},()=>new D)},dynamicLightCount:{value:0},brightness:{value:1},holeTile:{value:a},fogColor:{value:r.color},fogNear:{value:r.near},fogFar:{value:r.far}}}),c=new tt(xb(e),l);return c.name="terrain",c}function Bu(i,e,t,n){let r=Math.min(Math.max(Math.round(e/Be),0),le-1),s=(Math.min(Math.max(Math.round(t/Be),0),le-1)*le+r)*3;return n.setRGB(i[s],i[s+1],i[s+2])}var ol=new Set,Lu=[],ll=null;function Du(i){ll!==i&&(ol.clear(),Lu.length=0),ll=i}function os(i){let e=i.map!==void 0?i.map:ll,t=i.objectId??null,n=`${e??"none"}|${t??"none"}|${i.file.toLowerCase()}`;return ol.has(n)?!1:(ol.add(n),Lu.push({map:e,objectId:t,file:i.file,kind:i.kind}),!0)}var Iu={0:"Lorencia",1:"Dungeon",2:"Devias",3:"Noria",4:"Lost Tower",6:"Arena",7:"Atlans",8:"Tarkan",9:"Devil Square",10:"Icarus",11:"Blood Castle",18:"Chaos Castle",24:"Kalima",30:"Valley of Loren",31:"Land of Trials",36:"Lost Kalima",33:"Aida",34:"Crywolf Fortress",37:"Kanturu",38:"Kanturu Relics",39:"Kanturu Refinery Tower",40:"Silent Map",41:"Barracks of Balgass",42:"Balgass Refuge",45:"Illusion Temple",51:"Elveland",56:"Swamp of Calmness",57:"Raklion",58:"Raklion Hatchery",62:"Santa Village",63:"Vulcanus",64:"Duel Arena",65:"Doppelganger",69:"Imperial Guardian",79:"Loren Market",80:"Karutan 1",81:"Karutan 2",91:"Acheron",95:"Debenter",98:"Illusion Temple League",100:"Uruk Mountain",102:"Tormented Square"},G1=Nd(Iu),Pu=Object.keys(Iu).map(Number),Fu=[{maps:[12,13,14,15,16,17,52],name:"Blood Castle"},{maps:[19,20,21,22,23,53],name:"Chaos Castle"},{maps:[32],name:"Devil Square"},{maps:[45,46,47,48,49,50],name:"Illusion Temple"},{maps:[65,66,67,68],name:"Doppelganger"},{maps:[69,70,71,72],name:"Varka"},{maps:[25,26,27,28,29],name:"Kalima"},{maps:[92],name:"Acheron"},{maps:[96],name:"Debenter"},{maps:[97],name:"Chaos Castle Survival"},{maps:[99],name:"Illusion Temple League"},{maps:[101],name:"Uruk Mountain"}];var Sb={0:{types:[125,126],indoors:i=>i===4},2:{types:[81,82,96,98,99],indoors:i=>i===3||i>=10}},Cb=Eb([[[0],[130,131,132,133]],[[1],[39,40,51,52,60]],[[2],[91,100]],[[3],[38]],[[4],[24,25]],[[6],[38]],[[7],[22,39]],[[8],[60,63,64,70,76,83]],[[10],Je(0,5)],[[...Je(11,17),52],[9,10]],[[...Je(18,23),53],[...Je(6,12),...Je(18,35)]],[[...Je(24,29),36],Je(35,40)],[[30],[0,11,37,41,...Je(42,48),...Je(52,54),66,67,68,69,...Je(71,76),88]],[[31],[1,3,42,44,45,53]],[[33,54],[56,57,58,59,60,62,63,67,70]],[[34],[57,71,72,73,74,77,78,81,82,83,84]],[[35],[2,3,5,6]],[[37,40],[37,59,60,61,62,81,82,83,97,107,108]],[[38],[...Je(45,56),65]],[[39],[1,11,32,...Je(45,53),57,58,70]],[[41,42],[2,3,5,6,58,59,60,...Je(85,93)]],[[...Je(45,50)],Je(70,79)],[[51],[0,54,...Je(58,62),...Je(133,147),...Je(149,155)]],[[55],[84,85,87,89]],[[56],[57,71,72,73,74,77,78]],[[57,58],[70,80]],[[62],[26,27,28]],[[63],Je(0,6)],[[64],[34,35,36]],[[65],[70,80,99,101]],[[66],[...Je(0,6),47,48]],[[67],[22,47,48]],[[68],[37,47,48,59,60,61,62,81,82,83,97,107,108]],[[...Je(69,72)],[79,80,82,83,84,85,86,129,130,131,132]],[[73,74],[79,80,82,83,84,85,86,129,130,131]],[[79],[54,55,56,57,58,67]],[[80,81],[113,114,115,116,118]],[[91,92],[38,54,55,56,57,69,80]],[[95,96],Je(56,67)],[[97],Je(6,12)],[[98,99],Je(70,79)],[[100,101],[27,...Je(87,94),105,106]],[[93],[...Je(13,17),39,40,...Je(54,56)]],[[94],[38,54]]]);function Je(i,e){return Array.from({length:e-i+1},(t,n)=>i+n)}function Eb(i){let e={};for(let[t,n]of i)for(let r of t)e[r]=[...new Set([...e[r]??[],...n])];return e}var vb=[["Tree",0,13],["Grass",20,8],["Stone",30,5],["StoneStatue",40,3],["SteelStatue",43,1],["Tomb",44,3],["FireLight",50,2],["Bonfire",52,1],["DoungeonGate",55,1],["MerchantAnimal",56,2],["TreasureDrum",58,1],["TreasureChest",59,1],["Ship",60,1],["SteelWall",65,3],["SteelDoor",68,1],["StoneWall",69,6],["StoneMuWall",75,4],["Bridge",80,1],["Fence",81,4],["BridgeStone",85,1],["StreetLight",90,1],["Cannon",91,3],["Curtain",95,1],["Sign",96,2],["Carriage",98,4],["Straw",102,2],["Waterspout",105,1],["Well",106,4],["Hanging",110,1],["Stair",111,1],["House",115,5],["Tent",120,1],["HouseWall",121,6],["HouseEtc",127,3],["Light",130,3],["PoseBox",133,1],["Furniture",140,7],["Candle",150,1],["Beer",151,3]],_b=160,cl=Math.PI/180;function Nu(i,e){return`${i}${String(e).padStart(2,"0")}.bmd`}function ku(i){let e=new Map;if(i===1)for(let[t,n,r]of vb)for(let a=0;a<r;a++)e.set(n+a,Nu(t,a+1));else for(let t=0;t<_b;t++)e.set(t,Nu("Object",t+1));return e}var Uu=[{maps:[11,12,13,14,15,16,17,52],folder:12},{maps:[18,19,20,21,22,23,53,97],folder:19},{maps:[24,25,26,27,28,29,36],folder:25},{maps:[45,46,47,48,49,50],folder:47},{maps:[9,32],folder:10},{maps:[91,92],folder:92},{maps:[95,96],folder:96},{maps:[98,99],folder:99},{maps:[100,101],folder:101}];function Ou(i){return Uu.find(e=>e.maps.includes(i))?.folder??i+1}var j1=[...new Set([...Pu,...Uu.flatMap(i=>i.maps),...Fu.flatMap(i=>i.maps)])].sort((i,e)=>i-e);async function Hu(i){let e=Ou(i),t=`World${e}`,[n,r,a,s,o]=await Promise.all([mn(`/data/${t}/EncTerrain${e}.map`),mn(`/data/${t}/EncTerrain${e}.att`),mn(`/data/${t}/EncTerrain${e}.obj`),mn(`/data/${t}/TerrainHeight.OZB`),Tu(`${t}/TerrainLight.jpg`)]);return{mapNumber:i,worldNumber:e,dir:t,mapping:Td(n),flags:Rd(r),heights:Bd(s),objects:Ld(a).objects,light:o}}function Mb(i){let[e,t,n]=i.position,r=new On(i.angle[0]*cl,i.angle[1]*cl,i.angle[2]*cl,"ZYX");return new Ke().compose(new D(e,t,n),new Mt().setFromEuler(r),new D(i.scale,i.scale,i.scale))}function wb(i){return[i,"Item","Player","NPC","Monster","Skill"]}async function Ab(i,e,t,n,r,a){let s;try{s=await zu(t,n)}catch(c){let d=`${t}/${n}`;return os({map:i,objectId:e,file:d,kind:"model"})&&console.warn("Model missing:",d,c.message),[]}let o=qu(s,Wu(s,0,0)),l=new Ge;return Promise.all(o.map(async c=>{let d=await Vu(wb(t),c.textureName,{objectId:e}),u=new wa(c.geometry,d,r.length);return r.forEach((h,p)=>{u.setMatrixAt(p,Mb(h)),Bu(a,h.position[0],h.position[1],l),l.setRGB(Math.max(l.r,.22),Math.max(l.g,.22),Math.max(l.b,.22)),u.setColorAt(p,l)}),u.computeBoundingSphere(),u.userData.model=n,u}))}function Tb(i){let e=ku(i.worldNumber),t=new Map,n=Cb[i.mapNumber];for(let r of i.objects)!e.has(r.type)||n?.includes(r.type)||(t.has(r.type)||t.set(r.type,[]),t.get(r.type).push(r));return t}var Rb=[45,46,47,48,49,50,98,99];function Bb(i){return Rb.includes(i)?4:-1}async function Gu(i,e,t){Du(i.mapNumber);let n=new Ot,r=await Ru({worldDir:i.dir,heights:i.heights,mapping:i.mapping,light:i.light,fog:e,holeTile:Bb(i.mapNumber)});n.add(r);let a=ku(i.worldNumber),s=Tb(i),o=`Object${i.worldNumber}`,l=Sb[i.mapNumber],c=l?{meshes:[],indoors:l.indoors,alpha:1}:null,d=0;return await Promise.all([...s].map(async([u,h])=>{let p=await Ab(i.mapNumber,u,o,a.get(u),h,i.light);if(p.forEach(x=>n.add(x)),c&&l?.types.includes(u))for(let x of p){let y=x.material;x.userData.baseLook={transparent:y.transparent,depthWrite:y.depthWrite,opacity:y.opacity},c.meshes.push(x)}t?.(++d/s.size)})),{group:n,terrain:r,indoorFade:c&&c.meshes.length?c:null}}var Lb=new Map,Db=Promise.resolve(null);var Ib=!0;Ya(()=>{Lb.clear(),Db=Promise.resolve(null),Ib=!0});function Pb(i=An()){let e=i==="classic";return{season:i,isClassic:e,minimap:!0,cashShop:!e,muHelper:!e,masterLevel:!e,sdShield:!e,gens:!e,sockets:!e,eventsTableReminders:!1,inspectEquipment:!1,windowsOff:[]}}var sC=Pb();var lC=Object.freeze({minDamage:{en:"Min Damage",vi:"S\xE1t th\u01B0\u01A1ng t\u1ED1i thi\u1EC3u"},maxDamage:{en:"Max Damage",vi:"S\xE1t th\u01B0\u01A1ng t\u1ED1i \u0111a"},defense:{en:"Defense",vi:"Ph\xF2ng th\u1EE7"},attackSpeed:{en:"Attack Speed",vi:"T\u1ED1c \u0111\u1ED9 \u0111\xE1nh"},hp:{en:"Max HP",vi:"M\xE1u t\u1ED1i \u0111a"},mp:{en:"Max MP",vi:"Mana t\u1ED1i \u0111a"}});var Xu=!1;var $u=[1,.75,.65,.5],Yu=[24,30,60,120,144,0],ju=[.6,.8,1],Ku=["classic","enhanced","hd"],Ju=["auto","modern","classic"],Qt={renderScale:1,fpsCap:0,viewDistance:1,effects:!0,hideOtherPlayers:!1,hideWingsPets:!1,reducedEffects:!1,hdVisuals:"classic"};var pC=2560*1440;var mC={...Qt};var fC=1e3/60;var kb=[{name:"missions",key:"J",en:"Missions",vi:"Nhi\u1EC7m v\u1EE5 ng\xE0y",classic:!0},{name:"timetable",key:"H",en:"Events",vi:"S\u1EF1 ki\u1EC7n",classic:!0},{name:"worldBosses",key:"N",en:"World bosses",vi:"Boss th\u1EBF gi\u1EDBi",classic:!0},{name:"onboarding",key:"Y",en:"New-player guide",vi:"H\u01B0\u1EDBng d\u1EABn t\xE2n th\u1EE7",classic:!0},{name:"settings",key:"O",en:"Settings",vi:"C\xE0i \u0111\u1EB7t",classic:!0},{name:"community",key:"K",en:"Community",vi:"C\u1ED9ng \u0111\u1ED3ng",classic:!0,bagClosed:!0},{name:"luckyNumber",key:"L",en:"Lucky number",vi:"S\u1ED1 may m\u1EAFn",classic:!0,bagClosed:!0},{name:"chatCommands",key:"Shift+J",en:"Chat commands",vi:"L\u1EC7nh chat",classic:!0},{name:"market",key:"Shift+T",en:"Market",vi:"Ch\u1EE3",classic:!1},{name:"escrow",key:"Shift+C",en:"Safe trades",vi:"Giao d\u1ECBch b\u1EA3o \u0111\u1EA3m",classic:!1},{name:"jewelBank",key:"Shift+B",en:"Jewel bank",vi:"Ng\xE2n h\xE0ng ng\u1ECDc",classic:!1},{name:"seasonPlan",key:"Shift+V",en:"Season plan",vi:"L\u1ED9 tr\xECnh m\xF9a",classic:!1},{name:"topRaces",key:"Shift+D",en:"Top races",vi:"\u0110ua top",classic:!0},{name:"leftovers",key:"Shift+O",en:"Leftovers",vi:"\u0110\u1ED5i \u0111\u1ED3 d\u01B0",classic:!1},{name:"rankings",key:"Shift+H",en:"Rankings",vi:"B\u1EA3ng x\u1EBFp h\u1EA1ng",classic:!0},{name:"giftCodes",key:"Shift+X",en:"Gift code",vi:"M\xE3 qu\xE0",classic:!0},{name:"guildLevels",key:"Shift+G",en:"Guild level",vi:"C\u1EA5p bang h\u1ED9i",classic:!0},{name:"partyOptions",key:"Shift+P",en:"Quick party",vi:"T\u1ED5 \u0111\u1ED9i nhanh",classic:!0},{name:"mountChain",key:"Shift+U",en:"Mount chain",vi:"B\u1ED9 s\u01B0u t\u1EADp th\xFA c\u01B0\u1EE1i",classic:!1},{name:"marriage",key:"Shift+M",en:"Marriage",vi:"K\u1EBFt h\xF4n",classic:!1},{name:"addStats",key:"Shift+A",en:"Add stats",vi:"C\u1ED9ng \u0111i\u1EC3m",classic:!0},{name:"news",key:"Shift+N",en:"News",vi:"Tin t\u1EE9c",classic:!0},{name:"giftBox",key:"Alt+G",en:"Mailbox",vi:"H\u1ED9p th\u01B0",classic:!0},{name:"vip",key:"Alt+U",en:"VIP",vi:"VIP",classic:!1},{name:"arena",key:"Alt+A",en:"Arena",vi:"\u0110\u1EA5u tr\u01B0\u1EDDng",classic:!0},{name:"bugReport",key:"Alt+B",en:"Report a bug",vi:"B\xE1o l\u1ED7i",classic:!0},{name:"topUpMilestones",key:"Alt+T",en:"Top-up milestones",vi:"Th\u01B0\u1EDFng m\u1ED1c n\u1EA1p",classic:!0},{name:"muun",key:"Alt+N",en:"Muun",vi:"Muun",classic:!1,season9:!0},{name:"gremoryCase",key:"Alt+K",en:"Gremory Case",vi:"Kho Th\u01B0\u1EDFng Gremory",classic:!1,season9:!0},{name:"matching",key:"Alt+L",en:"Party and guild matching",vi:"T\xECm t\u1ED5 \u0111\u1ED9i v\xE0 bang h\u1ED9i",classic:!1,season9:!0},{name:"storeSearch",key:"Alt+S",en:"Store search",vi:"T\xECm c\u1EEDa h\xE0ng",classic:!1,season9:!0},{name:"eventInventory",key:"Alt+E",en:"Event bag",vi:"T\xFAi s\u1EF1 ki\u1EC7n",classic:!1,season9:!0},{name:"pentagram",key:"Ctrl+P",en:"Pentagram",vi:"Pentagram",classic:!1,season9:!0}];var SC=new Map(kb.map(i=>[i.name,i]));var Ub="hnmo.settings";var Ob=[75,80,90,100,125,150,175,200];var Hb=["compressed","original"];var Gb={quality:{...Qt},textSize:1,uiSize:100,showFps:!0,showPing:!1,textureQuality:"compressed",wakeLock:!1,hudMode:"auto",groundNames:!1,cameraLocked:!1,mapWeather:!0,classicPlus15:Xu,whisperSound:!0,translateItemNames:!0};function qn(i,e,t){return i.includes(e)?e:t}function zb(){let i={...Gb,quality:{...Qt}};try{let e=localStorage.getItem(Ub);if(e===null)return i;let t=JSON.parse(e),n=t.quality??{};i.quality={renderScale:qn($u,n.renderScale,Qt.renderScale),fpsCap:qn(Yu,n.fpsCap,Qt.fpsCap),viewDistance:qn(ju,n.viewDistance,Qt.viewDistance),effects:typeof n.effects=="boolean"?n.effects:Qt.effects,hideOtherPlayers:typeof n.hideOtherPlayers=="boolean"?n.hideOtherPlayers:Qt.hideOtherPlayers,hideWingsPets:typeof n.hideWingsPets=="boolean"?n.hideWingsPets:Qt.hideWingsPets,reducedEffects:typeof n.reducedEffects=="boolean"?n.reducedEffects:Qt.reducedEffects,hdVisuals:qn(Ku,n.hdVisuals,Qt.hdVisuals)},i.textSize=qn([0,1,2],t.textSize,1),i.uiSize=qn(Ob,t.uiSize,100),typeof t.showFps=="boolean"&&(i.showFps=t.showFps),typeof t.showPing=="boolean"&&(i.showPing=t.showPing),i.textureQuality=qn(Hb,t.textureQuality,"compressed"),typeof t.wakeLock=="boolean"?i.wakeLock=t.wakeLock:i.wakeLock=typeof window<"u"&&(window.matchMedia?.("(pointer: coarse)").matches??!1),i.hudMode=qn(Ju,t.hudMode,"auto"),typeof t.groundNames=="boolean"&&(i.groundNames=t.groundNames),typeof t.cameraLocked=="boolean"&&(i.cameraLocked=t.cameraLocked),typeof t.mapWeather=="boolean"&&(i.mapWeather=t.mapWeather),typeof t.classicPlus15=="boolean"&&(i.classicPlus15=t.classicPlus15),typeof t.whisperSound=="boolean"&&(i.whisperSound=t.whisperSound),typeof t.translateItemNames=="boolean"&&(i.translateItemNames=t.translateItemNames)}catch{}return i}function Zu(){return zb().textureQuality}var Vb=0,Wb=0,Qu=new Set;function dl(i){let e=++Vb;for(let n of Qu)n("start",e);let t=()=>{Wb++;for(let n of Qu)n("done",e)};return i.then(t,t),i}var qb=.25,Qi=new Map,Lr=new Map,eh=null,ls="";function oh(i){ls=i.replace(/\/+$/,""),Qi.clear(),Lr.clear(),Dr.clear()}function lh(i){if(!i.startsWith("/data/"))return i;let e=$o(i);return ls?`${ls}${e}`:e}Ya(()=>{Qi.clear(),Lr.clear(),Dr.clear()});async function mn(i){let e=lh(i);if(!Qi.has(e)){let t=dl(fetch(e).then(async n=>{if(!n.ok)throw new Error(`${n.status} ${e}`);return new Uint8Array(await n.arrayBuffer())}));t.catch(()=>Qi.delete(e)),Qi.set(e,t)}return Qi.get(e)}var Dr=new Map;function zu(i,e){let t=`/data/${i}/${e}`,n=Dr.get(t);return n||(n=mn(t).then(Dd),n.catch(()=>Dr.delete(t)),Dr.set(t,n)),n}var Xb=/^(?:[RHSN]|DC|DT)+$/;function ch(i){let e=i.toLowerCase(),t=e.endsWith(".tga");if(e==="mu_rgb_lights.jpg")return{isTga:t,additive:!0,hidden:!1};let n=i.indexOf("_"),r=n<0?"":i.slice(n+1,n+5).split(".")[0],a=Xb.test(r)?r:"",s=e.startsWith("hair");return{isTga:t,additive:a.includes("R")&&!a.includes("N")&&!s,hidden:a.includes("H")}}async function $b(i,e){let t=await mn(i);if(e){let{width:a,height:s,pixels:o}=Xa(t),l=new wn(o,a,s,yt);return l.needsUpdate=!0,l}let n=await createImageBitmap(new Blob([t],{type:"image/jpeg"})),r=new Pt(n);return r.flipY=!1,r.needsUpdate=!0,r}async function th(i){if(!eh)return null;let e=i.replace(/\.(ozj|ozt|ozp|jpe?g|tga|png)$/i,".ktx2");if(e===i)return null;try{let t=await dl(fetch(lh(e)));if(!t.ok)return null;let n=URL.createObjectURL(await t.blob());try{let r=await eh.loadAsync(n);return r.wrapS=r.wrapT=Vi,r.flipY=!1,r.needsUpdate=!0,r}finally{URL.revokeObjectURL(n)}}catch{return null}}function Yb(i,e){let t=`/data/${i}/${e}`,n=Zu(),r=`${n}:${t}`;if(!Lr.has(r)){let{isTga:a}=ch(e),s=An(),o=(async()=>{if(n==="compressed"&&!Qb(await dh(),i,e,s)){let l=await th(t);if(l)return l}try{let l=await $b(t,a);return l.wrapS=l.wrapT=Vi,l.generateMipmaps=!0,l.minFilter=ri,l.magFilter=gt,l}catch(l){if(n!=="compressed"){let c=await th(t);if(c)return c}throw l}})().catch(()=>null);Lr.set(r,o)}return Lr.get(r)}var ul=null;function dh(){return ul||(ul=(async()=>{try{if(typeof fetch!="function")return null;let i=await fetch(`${ls}/data/manifest.json`);if(!i.ok)return null;let e=await i.json();return Array.isArray(e.files)?new Set(e.files.filter(t=>typeof t=="string").map(t=>t.toLowerCase())):null}catch{return null}})()),ul}var jb={".jpg":".ozj",".jpeg":".ozj",".tga":".ozt",".png":".ozp"};function Kb(i,e,t){let n=`${e}/${t}`.replace(/\\/g,"/").toLowerCase();if(i.has(n))return!0;let r=n.lastIndexOf(".");if(r>=0){let a=n.slice(r),s=n.slice(0,r),o=jb[a];if(o&&i.has(s+o)||(o||a===".ozj"||a===".ozt"||a===".ozp")&&i.has(`${s}.ktx2`))return!0}return!1}var Jb=/^(world|object)(83|92|94|95|96|99|101|103)$/i;function uh(i,e){let t=/^s9\//i.test(i),n=[i];!t&&(e==="s9"||Jb.test(i))&&n.push(`s9/${i}`);let r=n[n.length-1];return/^s9\/item(\/|$)/i.test(r)&&n.push(`${r}/texture`),t&&n.push(i.slice(3)),n}function Zb(i,e,t,n){if(!i)return e;let r=e.filter(a=>uh(a,n).some(s=>Kb(i,s,t)));return r.length>0?r:e}function Qb(i,e,t,n){if(!i)return!1;let r=uh(e,n).map(s=>`${s}/${t}`.replace(/\\/g,"/").toLowerCase().replace(/\.[^./]*$/,"")),a=s=>r.some(o=>s.some(l=>i.has(o+l)));return a([".ozj",".jpg",".jpeg"])&&a([".ozt",".tga"])}async function eS(i,e,t){let n=Array.isArray(i)?i:[i],r=await dh();for(let s of Zb(r,n,e,An())){let o=await Yb(s,e);if(o)return o}let a=`${n[0]??""}/${e}`;return os({map:t?.map,objectId:t?.objectId,file:a,kind:"texture"})&&console.warn("Texture missing:",e,"in",n.join(", ")),null}var tS="hid";async function Vu(i,e,{glow:t=!1,objectId:n}={}){let{isTga:r,additive:a,hidden:s}=ch(e),o=t||a;if(s||e.startsWith(tS))return new Gt({visible:!1});let l=await eS(i,e,{objectId:n}),c=new Gt({map:l,color:16777215,side:Ut});return l||c.color.set(8421504),o?Object.assign(c,{blending:sa,transparent:!0,depthWrite:!1}):r&&e.toLowerCase().includes("shadow")?Object.assign(c,{transparent:!0,depthWrite:!1}):r&&(c.alphaTest=qb),c}var hl=new Mt,nh=new Mt,ih=new On(0,0,0,"ZYX"),Br=new D,rh=new D,nS=new D(1,1,1);function ah(i,e,t,n){let r=e*3;t.set(i.positions[r],i.positions[r+1],i.positions[r+2]),ih.set(i.rotations[r],i.rotations[r+1],i.rotations[r+2],"ZYX"),n.setFromEuler(ih)}function iS(i,e){let t=i.actions[e]??i.actions[0],n=Math.max(1,t?.numKeys||1);return t?.lockPositions&&n>1?n-1:n}function Wu(i,e,t,n){let r=i.actions[e]?e:0,a=Math.max(1,i.actions[r]?.numKeys||1),s=iS(i,r),o=i.actions[r]?.lockPositions===!0,l=Math.floor(t)%s,c=(l+1)%a,d=t-Math.floor(t),u=n||i.bones.map(()=>new Ke);return i.bones.forEach((h,p)=>{let x=u[p];if(h.dummy||!h.frames[r]||h.frames[r].positions.length===0)x.identity();else{let y=h.frames[r];ah(y,l,Br,hl),ah(y,c,rh,nh),Br.lerp(rh,d),hl.slerp(nh,d),p===0&&o&&Br.set(y.positions[0],y.positions[1],Br.z),x.compose(Br,hl,nS)}h.parent>=0&&h.parent<p&&x.premultiply(u[h.parent])}),u}var sh=[[0,1,2],[0,2,3]];function rS(i){let e=[],t=[],n=[],r=[],a=[];for(let s of i.triangles){let o=s.corners===4?sh:sh.slice(0,1);for(let l of o)for(let c of l){let d=i.vertices[s.vertex[c]];if(!d)continue;let u=i.texCoords[s.texCoord[c]]||[0,0],h=i.normals[s.normal[c]]||{node:d.node,normal:[0,0,1]};e.push(d.node),t.push(d.position[0],d.position[1],d.position[2]),n.push(h.node),r.push(h.normal[0],h.normal[1],h.normal[2]),a.push(u[0],u[1])}}return{nodes:Int16Array.from(e),local:Float32Array.from(t),normalNodes:Int16Array.from(n),localNormals:Float32Array.from(r),uvs:Float32Array.from(a)}}var fn=new D,aS=new Ue;function sS(i,e,t){for(let n=0;n<i.nodes.length;n++){fn.set(i.local[n*3],i.local[n*3+1],i.local[n*3+2]);let r=e[i.nodes[n]];r&&fn.applyMatrix4(r),t[n*3]=fn.x,t[n*3+1]=fn.y,t[n*3+2]=fn.z}}function oS(i,e,t){for(let n=0;n<i.normalNodes.length;n++){fn.set(i.localNormals[n*3],i.localNormals[n*3+1],i.localNormals[n*3+2]);let r=e[i.normalNodes[n]];r&&fn.applyMatrix3(aS.setFromMatrix4(r)),t[n*3]=fn.x,t[n*3+1]=fn.y,t[n*3+2]=fn.z}}function qu(i,e){return i.meshes.map((t,n)=>{let r=rS(t),a=new Float32Array(r.local.length),s=new Float32Array(r.localNormals.length);sS(r,e,a),oS(r,e,s);let o=new wt;return o.setAttribute("position",new rt(a,3)),o.setAttribute("normal",new rt(s,3)),o.setAttribute("uv",new rt(r.uvs,2)),o.computeBoundingSphere(),{geometry:o,skin:r,textureName:t.textureName,meshIndex:n}})}var NE=new Ke;var hh={color:new Ge(1448224),near:1800,far:7600},lS={safezone:zt.SAFEZONE,blocked:zt.NOMOVE,noground:zt.NOGROUND,water:zt.WATER,clear:0},pl=new D(0,1250,1380),$t=le*le;function cS(i){let e=atob(i),t=new Uint8Array($t),n=Math.min(e.length,$t);for(let r=0;r<n;r++)t[r]=e.charCodeAt(r);return t}function ml(i){let e="";for(let n=0;n<i.length;n+=32768)e+=String.fromCharCode(...i.subarray(n,n+32768));return btoa(e)}function dS(i){let e=new wt,t=new Float32Array($t*3);for(let s=0;s<le;s++)for(let o=0;o<le;o++){let l=s*le+o;t.set([o*Be,s*Be,i[l]],l*3)}let n=new Uint32Array((le-1)*(le-1)*6),r=0;for(let s=0;s<le-1;s++)for(let o=0;o<le-1;o++){let l=s*le+o,c=l+1,d=l+le,u=d+1;n.set([l,c,u,l,u,d],r),r+=6}e.setAttribute("position",new rt(t,3)),e.setIndex(new rt(n,1)),e.computeVertexNormals();let a=new Ba({color:4544570,side:Ut});return new tt(e,a)}var fl=class{host;dotNet;canvas;renderer=null;scene=new _a;root=new Ot;ambientLight=new Ia(16777215,.85);sunLight=new Da(16774358,.9);camera;controls=null;raycaster=new Pa;overlayGroup=new Ot;markerGroup=new Ot;objectPreviewGroup=new Ot;cursorMesh;world=null;fallbackMesh=null;raycastTarget=null;currentMapNumber=0;heights=new Float32Array($t);lightData=new Float32Array($t*3).fill(1);tileFlags=new Uint8Array($t);worldObjects=[];selectedObjectIndex=-1;objectsDirty=!1;lightsDirty=!1;lightBrushRgb=[1,.85,.55];lightBrushIntensity=.45;overlayBytes=new Uint8Array($t*4);overlayTexture;overlayMaterial;overlayMesh;tool="inspect";brushRadius=2;cameraMode="orbit";showOverlay=!0;overlayOpacity=.52;showSpawns=!0;showGates=!0;spawns=[];enterGates=[];exitGates=[];undoStack=[];redoStack=[];activeStroke=null;isPainting=!1;animId=0;resizeObserver=null;disposed=!1;constructor(e,t,n={}){this.host=e,this.dotNet=t,oh(n.dataBaseUrl??"api/world-editor"),this.host.innerHTML="",this.canvas=document.createElement("canvas"),this.canvas.id="world-editor-canvas",this.canvas.style.width="100%",this.canvas.style.height="100%",this.canvas.style.display="block",this.canvas.style.touchAction="none",this.host.append(this.canvas),this.scene.background=hh.color,this.scene.add(this.ambientLight),this.sunLight.position.set(16e3,22e3,14e3),this.scene.add(this.sunLight),this.root.rotation.x=-Math.PI/2,this.scene.add(this.root),this.camera=new It(35,16/9,10,22e3),this.focusTile(128,128);try{this.renderer=new gr({canvas:this.canvas,antialias:!0,preserveDrawingBuffer:!0}),this.renderer.outputColorSpace=sn,this.renderer.setPixelRatio(Math.min(window.devicePixelRatio||1,2))}catch(s){console.warn("WebGL unavailable in WorldEditor:",s)}this.renderer&&(this.controls=new Ha(this.camera,this.canvas),this.controls.enableDamping=!0,this.controls.dampingFactor=.08,this.controls.maxDistance=14e3,this.controls.minDistance=400,this.controls.target.set(128*Be,0,-128*Be),this.controls.update()),this.overlayTexture=new wn(this.overlayBytes,le,le,yt),this.overlayTexture.magFilter=lt,this.overlayTexture.minFilter=lt,this.overlayTexture.needsUpdate=!0;let r=new xr(le*Be,le*Be,1,1);r.translate(le*Be/2,le*Be/2,18),this.overlayMaterial=new Gt({map:this.overlayTexture,transparent:!0,opacity:this.overlayOpacity,depthWrite:!1,side:Ut}),this.overlayMesh=new tt(r,this.overlayMaterial),this.overlayGroup.add(this.overlayMesh),this.root.add(this.overlayGroup),this.root.add(this.markerGroup),this.root.add(this.objectPreviewGroup);let a=new wt().setFromPoints([new D(-Be/2,-Be/2,24),new D(Be/2,-Be/2,24),new D(Be/2,Be/2,24),new D(-Be/2,Be/2,24)]);this.cursorMesh=new Aa(a,new yr({color:16766287})),this.cursorMesh.visible=!1,this.root.add(this.cursorMesh),this.attachEvents(),this.resize(),this.startLoop()}async setMap(e,t,n,r,a){this.tileFlags=cS(t),this.spawns=n??[],this.enterGates=r??[],this.exitGates=a??[],this.currentMapNumber=e,this.worldObjects=[],this.selectedObjectIndex=-1,this.objectsDirty=!1,this.lightsDirty=!1,this.undoStack.length=0,this.redoStack.length=0,this.world&&(this.root.remove(this.world.group),this.world=null),this.fallbackMesh&&(this.root.remove(this.fallbackMesh),this.fallbackMesh.geometry.dispose(),this.fallbackMesh=null);let s="terrain-attributes-fallback",o=0;try{let l=await Hu(e);this.heights=l.heights,this.lightData=l.light,this.worldObjects=l.objects.map(c=>({type:c.type,position:[...c.position],angle:[...c.angle],scale:c.scale})),this.world=await Gu(l,hh),this.root.add(this.world.group),this.raycastTarget=this.world.terrain,o=this.worldObjects.length,s="full-3d-world"}catch{this.heights=new Float32Array($t),this.lightData=new Float32Array($t*3).fill(1),this.fallbackMesh=dS(this.heights),this.root.add(this.fallbackMesh),this.raycastTarget=this.fallbackMesh}return this.rebuildOverlayTexture(),this.rebuildMarkers(),this.rebuildObjectPreview(),this.notifyHistory(),{mode:s,objectCount:o}}setTool(e,t){this.tool=e,this.brushRadius=Math.max(1,Math.min(12,Math.round(t||1))),this.controls&&(this.controls.enabled=this.tool==="inspect")}setOverlayOptions(e,t,n,r){this.showOverlay=e,this.overlayOpacity=Math.max(.05,Math.min(1,t)),this.overlayGroup.visible=this.showOverlay,this.overlayMaterial.opacity=this.overlayOpacity,this.showSpawns=n,this.showGates=r,this.rebuildMarkers()}setCameraMode(e,t,n){this.cameraMode=e,this.focusTile(t??128,n??128)}focusTile(e,t){let n=Math.max(0,Math.min(le-1,Math.round(e))),r=Math.max(0,Math.min(le-1,Math.round(t))),a=n*Be,s=-r*Be,o=this.heights[r*le+n]||0;this.cameraMode==="player"?this.camera.position.set(a+pl.x,o+pl.y,s+pl.z):this.camera.position.set(a+2400,o+3400,s+2800),this.controls?(this.controls.target.set(a,o,s),this.controls.update()):this.camera.lookAt(a,o,s)}updateEntities(e,t,n){this.spawns=e??[],this.enterGates=t??[],this.exitGates=n??[],this.rebuildMarkers()}paintAtTile(e,t,n,r){let a=n??this.tool,s=lS[a];if(s===void 0)return 0;let o=Math.max(1,Math.min(12,Math.round(r??this.brushRadius))),l=this.activeStroke??new Map,c=o-1,d=0;for(let u=-c;u<=c;u++)for(let h=-c;h<=c;h++){if(o>2&&h*h+u*u>c*c+1)continue;let p=e+h,x=t+u;if(p<0||x<0||p>=le||x>=le)continue;let y=x*le+p,f=l.get(y)?.before??this.tileFlags[y],m=s;this.tileFlags[y]!==m&&(this.tileFlags[y]=m,l.set(y,{before:f,after:m}),d++)}return d>0&&(this.rebuildOverlayTexture(),this.activeStroke||this.pushStroke(l)),d}undo(){let e=this.undoStack.pop();if(!e)return!1;for(let t=0;t<e.indices.length;t++)this.tileFlags[e.indices[t]]=e.before[t];return this.redoStack.push(e),this.rebuildOverlayTexture(),this.notifyHistory(),!0}redo(){let e=this.redoStack.pop();if(!e)return!1;for(let t=0;t<e.indices.length;t++)this.tileFlags[e.indices[t]]=e.after[t];return this.undoStack.push(e),this.rebuildOverlayTexture(),this.notifyHistory(),!0}getTileFlagsBase64(){return ml(this.tileFlags)}getObjects(e=0,t=80){let n=Math.max(0,e),r=this.worldObjects.slice(n,n+t).map((a,s)=>({index:n+s,type:a.type,x:Math.round(a.position[0]),y:Math.round(a.position[1]),z:Math.round(a.position[2]),angleX:Math.round(a.angle[0]),angleY:Math.round(a.angle[1]),angleZ:Math.round(a.angle[2]),scale:Number(a.scale.toFixed(2))}));return{total:this.worldObjects.length,items:r}}addObject(e,t,n,r=1){let a=Math.max(0,Math.min(le-1,Math.round(t))),s=Math.max(0,Math.min(le-1,Math.round(n))),o=this.heights[s*le+a]||0;return this.worldObjects.push({type:Math.max(0,Math.round(e)),position:[(a+.5)*Be,(s+.5)*Be,o],angle:[0,0,0],scale:Math.max(.1,Math.min(10,r||1))}),this.objectsDirty=!0,this.selectedObjectIndex=this.worldObjects.length-1,this.rebuildObjectPreview(),this.selectedObjectIndex}selectObject(e){if(this.selectedObjectIndex=e>=0&&e<this.worldObjects.length?e:-1,this.rebuildObjectPreview(),this.selectedObjectIndex>=0){let t=this.worldObjects[this.selectedObjectIndex];this.focusTile(t.position[0]/Be,t.position[1]/Be)}}updateObjectTransform(e,t,n,r,a,s,o,l){let c=this.worldObjects[e];return c?(c.position=[t,n,r],c.angle=[a,s,o],c.scale=Math.max(.05,Math.min(20,l||1)),this.objectsDirty=!0,this.selectedObjectIndex=e,this.rebuildObjectPreview(),!0):!1}removeObject(e){return e<0||e>=this.worldObjects.length?!1:(this.worldObjects.splice(e,1),this.objectsDirty=!0,this.selectedObjectIndex>=this.worldObjects.length&&(this.selectedObjectIndex=this.worldObjects.length-1),this.rebuildObjectPreview(),!0)}getRawObjectsBase64(){if(!this.objectsDirty&&this.worldObjects.length===0)return null;let e=30,t=new Uint8Array(4+this.worldObjects.length*e);t[0]=0,t[1]=this.currentMapNumber&255;let n=new DataView(t.buffer);n.setInt16(2,this.worldObjects.length,!0);let r=4;for(let a of this.worldObjects)n.setInt16(r,a.type,!0),n.setFloat32(r+2,a.position[0],!0),n.setFloat32(r+6,a.position[1],!0),n.setFloat32(r+10,a.position[2],!0),n.setFloat32(r+14,a.angle[0],!0),n.setFloat32(r+18,a.angle[1],!0),n.setFloat32(r+22,a.angle[2],!0),n.setFloat32(r+26,a.scale,!0),r+=e;return ml(t)}setLightBrush(e,t){let n=new Ge(e||"#ffd98c");this.lightBrushRgb=[n.r,n.g,n.b],this.lightBrushIntensity=Math.max(.05,Math.min(1,t||.45))}setAmbientLight(e,t){this.ambientLight.color.set(e||"#ffffff"),this.ambientLight.intensity=Math.max(.1,Math.min(3,t||.85)),this.world?.terrain.material.uniforms.brightness&&(this.world.terrain.material.uniforms.brightness.value=this.ambientLight.intensity)}paintLightAtTile(e,t,n){let r=Math.max(1,Math.min(12,Math.round(n??this.brushRadius))),a=r-1,s=0,[o,l,c]=this.lightBrushRgb,d=this.lightBrushIntensity;for(let u=-a;u<=a;u++)for(let h=-a;h<=a;h++){let p=Math.hypot(h,u);if(r>2&&p>a+.5)continue;let x=e+h,y=t+u;if(x<0||y<0||x>=le||y>=le)continue;let f=r<=1?d:d*Math.max(.15,1-p/(a+1)),m=(y*le+x)*3;this.lightData[m]=Math.min(1,this.lightData[m]*(1-f)+o*f),this.lightData[m+1]=Math.min(1,this.lightData[m+1]*(1-f)+l*f),this.lightData[m+2]=Math.min(1,this.lightData[m+2]*(1-f)+c*f),s++}if(s>0){this.lightsDirty=!0;let u=this.world?.terrain.material.uniforms.lightMap?.value,h=u?.image?.data;if(u&&h instanceof Uint8Array){let p=h;for(let x=0;x<$t;x++)p[x*4]=Math.round(this.lightData[x*3]*255),p[x*4+1]=Math.round(this.lightData[x*3+1]*255),p[x*4+2]=Math.round(this.lightData[x*3+2]*255),p[x*4+3]=255;u.needsUpdate=!0}}return s}getLightMapJpegBase64(e=!1){if(!e&&!this.lightsDirty)return null;let t=document.createElement("canvas");t.width=le,t.height=le;let n=t.getContext("2d");if(!n)return null;let r=n.createImageData(le,le);for(let o=0;o<$t;o++)r.data[o*4]=Math.round(Math.max(0,Math.min(1,this.lightData[o*3]))*255),r.data[o*4+1]=Math.round(Math.max(0,Math.min(1,this.lightData[o*3+1]))*255),r.data[o*4+2]=Math.round(Math.max(0,Math.min(1,this.lightData[o*3+2]))*255),r.data[o*4+3]=255;n.putImageData(r,0,0);let a=t.toDataURL("image/jpeg",.92),s=a.indexOf(",");return s>=0?a.slice(s+1):null}captureMinimapRgba(e=256){let t=Math.max(128,Math.min(512,Math.round(e))),n=new Uint8Array(t*t*4);if(this.renderer){let o=this.overlayGroup.visible,l=this.markerGroup.visible,c=this.objectPreviewGroup.visible,d=this.cursorMesh.visible;this.overlayGroup.visible=!1,this.markerGroup.visible=!1,this.objectPreviewGroup.visible=!1,this.cursorMesh.visible=!1;let u=le*Be,h=new Xi(0,u,0,-u,10,2e4);h.position.set(0,1e4,0),h.lookAt(0,0,0),h.updateProjectionMatrix();let p=new on(t,t,{format:yt,type:Jt}),x=this.renderer.getRenderTarget();this.renderer.setRenderTarget(p),this.renderer.render(this.scene,h);let y=new Uint8Array(t*t*4);this.renderer.readRenderTargetPixels(p,0,0,t,t,y),this.renderer.setRenderTarget(x),p.dispose();let f=t*4;for(let m=0;m<t;m++)n.set(y.subarray((t-1-m)*f,(t-m)*f),m*f);this.overlayGroup.visible=o,this.markerGroup.visible=l,this.objectPreviewGroup.visible=c,this.cursorMesh.visible=d}else for(let o=0;o<t;o++){let l=Math.floor(o/t*le);for(let c=0;c<t;c++){let d=Math.floor(c/t*le),u=l*le+d,h=(o*t+c)*4,p=this.tileFlags[u];p&zt.WATER?(n[h]=48,n[h+1]=110,n[h+2]=190):p&zt.SAFEZONE?(n[h]=170,n[h+1]=175,n[h+2]=185):p&zt.NOMOVE?(n[h]=90,n[h+1]=55,n[h+2]=55):(n[h]=72,n[h+1]=128,n[h+2]=74),n[h+3]=255}}let r="",a=document.createElement("canvas");a.width=t,a.height=t;let s=a.getContext("2d");if(s){let o=s.createImageData(t,t);o.data.set(n),s.putImageData(o,0,0),r=a.toDataURL("image/png")}return{width:t,height:t,rgbaBase64:ml(n),previewDataUrl:r}}getStateSummary(){let e=0,t=0;for(let n=0;n<$t;n++)this.tileFlags[n]&zt.SAFEZONE&&e++,this.tileFlags[n]&zt.NOMOVE&&t++;return{tool:this.tool,brushRadius:this.brushRadius,undoDepth:this.undoStack.length,redoDepth:this.redoStack.length,safezoneCount:e,blockedCount:t,objectCount:this.worldObjects.length,lightsDirty:this.lightsDirty,objectsDirty:this.objectsDirty}}rebuildObjectPreview(){for(;this.objectPreviewGroup.children.length>0;){let e=this.objectPreviewGroup.children.pop();e instanceof tt&&e.geometry.dispose()}if(this.selectedObjectIndex>=0&&this.selectedObjectIndex<this.worldObjects.length){let e=this.worldObjects[this.selectedObjectIndex],t=new tt(new pn(140*Math.max(.5,e.scale),140*Math.max(.5,e.scale),220*Math.max(.5,e.scale)),new Gt({color:16771584,wireframe:!0}));t.position.set(e.position[0],e.position[1],e.position[2]+90),t.rotation.set(e.angle[0]*(Math.PI/180),e.angle[1]*(Math.PI/180),e.angle[2]*(Math.PI/180),"ZYX"),this.objectPreviewGroup.add(t)}if(this.objectsDirty){let e=new Gt({color:16766287,wireframe:!0}),t=this.worldObjects.slice(-40);for(let n of t){let r=new tt(new pn(70*Math.max(.5,n.scale),70*Math.max(.5,n.scale),120*Math.max(.5,n.scale)),e);r.position.set(n.position[0],n.position[1],n.position[2]+60),this.objectPreviewGroup.add(r)}}}dispose(){this.disposed=!0,cancelAnimationFrame(this.animId),this.resizeObserver?.disconnect(),this.controls?.dispose(),this.overlayTexture.dispose(),this.overlayMaterial.dispose(),this.renderer?.dispose()}pushStroke(e){if(e.size===0)return;let t=[],n=[],r=[];for(let[a,s]of e)s.before!==s.after&&(t.push(a),n.push(s.before),r.push(s.after));t.length!==0&&(this.undoStack.push({indices:t,before:n,after:r}),this.undoStack.length>60&&this.undoStack.shift(),this.redoStack.length=0,this.notifyHistory())}notifyHistory(){this.dotNet?.invokeMethodAsync("OnHistoryChangedAsync",this.undoStack.length>0,this.redoStack.length>0).catch(()=>{})}rebuildOverlayTexture(){for(let e=0;e<$t;e++){let t=this.tileFlags[e],n=e*4;t&zt.NOMOVE?(this.overlayBytes[n]=210,this.overlayBytes[n+1]=60,this.overlayBytes[n+2]=60,this.overlayBytes[n+3]=210):t&zt.NOGROUND?(this.overlayBytes[n]=20,this.overlayBytes[n+1]=20,this.overlayBytes[n+2]=24,this.overlayBytes[n+3]=230):t&zt.WATER?(this.overlayBytes[n]=48,this.overlayBytes[n+1]=128,this.overlayBytes[n+2]=230,this.overlayBytes[n+3]=195):t&zt.SAFEZONE?(this.overlayBytes[n]=215,this.overlayBytes[n+1]=220,this.overlayBytes[n+2]=230,this.overlayBytes[n+3]=185):(this.overlayBytes[n]=65,this.overlayBytes[n+1]=185,this.overlayBytes[n+2]=95,this.overlayBytes[n+3]=90)}this.overlayTexture.needsUpdate=!0}rebuildMarkers(){for(;this.markerGroup.children.length>0;){let e=this.markerGroup.children.pop();e instanceof tt&&e.geometry.dispose()}if(this.showSpawns){let e=new Gt({color:16750592,wireframe:!0});for(let t of this.spawns){let n=Math.max(1,t.x2-t.x1+1)*Be,r=Math.max(1,t.y2-t.y1+1)*Be,a=((t.x1+t.x2)/2+.5)*Be,s=((t.y1+t.y2)/2+.5)*Be,o=this.heights[Math.min(255,t.y1)*le+Math.min(255,t.x1)]+60,l=new tt(new pn(n,r,110),e);l.position.set(a,s,o),this.markerGroup.add(l)}}if(this.showGates){let e=new Gt({color:58879,wireframe:!1,transparent:!0,opacity:.72}),t=new Gt({color:11766015,wireframe:!1,transparent:!0,opacity:.72});for(let n of this.enterGates){let r=Math.max(1,n.x2-n.x1+1)*Be,a=Math.max(1,n.y2-n.y1+1)*Be,s=((n.x1+n.x2)/2+.5)*Be,o=((n.y1+n.y2)/2+.5)*Be,l=this.heights[Math.min(255,n.y1)*le+Math.min(255,n.x1)]+75,c=new tt(new pn(r,a,150),e);c.position.set(s,o,l),this.markerGroup.add(c)}for(let n of this.exitGates){let r=Math.max(1,n.x2-n.x1+1)*Be,a=Math.max(1,n.y2-n.y1+1)*Be,s=((n.x1+n.x2)/2+.5)*Be,o=((n.y1+n.y2)/2+.5)*Be,l=this.heights[Math.min(255,n.y1)*le+Math.min(255,n.x1)]+75,c=new tt(new Ra(Math.max(r,a)*.4,Math.max(r,a)*.4,150,12),t);c.rotation.x=Math.PI/2,c.position.set(s,o,l),this.markerGroup.add(c)}}}pickTile(e,t){let n=this.raycastTarget??this.overlayMesh,r=this.canvas.getBoundingClientRect();if(r.width<=0||r.height<=0)return null;let a=new Ae((e-r.left)/r.width*2-1,-((t-r.top)/r.height)*2+1);this.raycaster.setFromCamera(a,this.camera);let s=this.raycaster.intersectObject(n,!1);if(s.length===0)return null;let o=this.root.worldToLocal(s[0].point.clone()),l=Math.floor(o.x/Be),c=Math.floor(o.y/Be);return l<0||c<0||l>=le||c>=le?null:{x:l,y:c}}attachEvents(){this.canvas.addEventListener("pointerdown",t=>{if(t.button!==0||this.tool==="inspect")return;let n=this.pickTile(t.clientX,t.clientY);if(n){if(this.tool==="spawn"||this.tool==="enterGate"||this.tool==="exitGate"||this.tool==="addObject"){this.dotNet?.invokeMethodAsync("OnTerrainPlaceRequestedAsync",n.x,n.y,this.tool).catch(()=>{});return}if(this.tool==="lightPaint"){this.isPainting=!0,this.paintLightAtTile(n.x,n.y),this.canvas.setPointerCapture(t.pointerId);return}this.isPainting=!0,this.activeStroke=new Map,this.paintAtTile(n.x,n.y),this.canvas.setPointerCapture(t.pointerId)}}),this.canvas.addEventListener("pointermove",t=>{let n=this.pickTile(t.clientX,t.clientY);if(n){let r=n.y*le+n.x,a=this.heights[r]||0;this.cursorMesh.visible=!0,this.cursorMesh.position.set((n.x+.5)*Be,(n.y+.5)*Be,a),this.cursorMesh.scale.setScalar(Math.max(1,this.brushRadius)),this.dotNet?.invokeMethodAsync("OnCursorMovedAsync",n.x,n.y,this.tileFlags[r],Math.round(a)).catch(()=>{}),this.isPainting&&(this.tool==="lightPaint"?this.paintLightAtTile(n.x,n.y):this.activeStroke&&this.paintAtTile(n.x,n.y))}else this.cursorMesh.visible=!1});let e=()=>{this.isPainting&&(this.isPainting=!1,this.activeStroke&&(this.pushStroke(this.activeStroke),this.activeStroke=null))};this.canvas.addEventListener("pointerup",e),this.canvas.addEventListener("pointercancel",e),typeof ResizeObserver<"u"&&(this.resizeObserver=new ResizeObserver(()=>this.resize()),this.resizeObserver.observe(this.host))}resize(){let e=Math.max(320,this.host.clientWidth||800),t=Math.max(240,this.host.clientHeight||520);this.camera.aspect=e/t,this.camera.updateProjectionMatrix(),this.renderer?.setSize(e,t,!1)}startLoop(){let e=()=>{this.disposed||(this.controls?.update(),this.renderer?.render(this.scene,this.camera),this.animId=requestAnimationFrame(e))};this.animId=requestAnimationFrame(e)}};function zE(i,e,t={}){return new fl(i,e,t)}export{fl as WorldEditorViewport,zE as createWorldEditor};
/*! Bundled license information:

three/build/three.module.js:
  (**
   * @license
   * Copyright 2010-2023 Three.js Authors
   * SPDX-License-Identifier: MIT
   *)
*/
